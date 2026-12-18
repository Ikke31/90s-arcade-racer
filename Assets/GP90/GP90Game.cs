using System.Collections.Generic;
using FluffyUnderware.Curvy;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Rewired;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GP90
{
    public enum GameMode { Race, FreeRun, HotLap, Practice }

    /// <summary>
    /// Menu and game-mode layer added on top of the original 90s GP bonus stage.
    /// The original race logic (PlayMaker state machines, car physics, AI) is left untouched;
    /// this class decides when the race starts, switches a few things per mode, and can swap in
    /// another track or car body before the stage starts.
    /// </summary>
    public class GP90Game : MonoBehaviour
    {
        private enum Phase { Menu, Starting, Racing, Finished }

        private static GP90Game _instance;

        // --- selection (static: this object does not survive a reload of the stage) ---
        private static GameMode _mode;
        private static int _track;
        private static bool _reverse;
        private static int _car;
        private static bool _prefsLoaded;
        private static bool _autoStart;
        private static int _setupSceneHandle = -1;

        // --- state of the currently loaded scene ---
        private Phase _phase;
        private bool _loadedReverse;
        private int _loadedTrack;
        private int _loadedCar;
        private PlayMakerFSM _raceManager;
        private PlayMakerFSM _timerFsm;
        private GameObject _pressStart;
        private GameObject _timerHud;
        private GameObject _menuCamera;
        private bool _uiMapsDisabled;
        private float _endStateSince = -1f;
        private string _resultText = "";
        private string _trackProblem = "";
        private PlayMakerFSM _pauseMenu;
        private bool _pauseQuitPatched;
        private CurvySpline _mainLine;
        private GameObject _carObject, _lapLine;
        private Transform _trackRoot;

        // --- hot lap ---
        private int _lastLapCount;
        private float _raceStartTime = -1f;
        private float _lapStartTime = -1f;
        private float _lapTime = -1f;
        private bool _warmupDone;
        private bool _newRecord;
        private const float LaunchCrossingWindow = 20f; // a line crossing this soon after the start is not a lap

        // --- menu ---
        private const int RowCount = 5; // mode, track, direction, car, start
        private int _row;
        private float _axisRepeatAt;
        private static readonly string[] ModeNames = { "RACE", "FREE RUN", "HOT LAP", "PRACTICE" };
        private static readonly string[] ModeHints =
        {
            "Race against the clock and the other cars.",
            "No timer and no lap limit. Just drive.",
            "Time attack on an empty track: one lap to get up to speed, then one timed lap.",
            "Alone on the track, no timer, every lap timed. T: back on track  F: mark a spot  C: show walls.",
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            SceneManager.sceneLoaded += OnSceneLoadedStatic;
            EnsureInstance();
        }

        private static void EnsureInstance()
        {
            if (_instance != null) return;
            var go = new GameObject("GP90Game");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<GP90Game>();
            go.AddComponent<GP90TuningPanel>();
        }

        private static void OnSceneLoadedStatic(Scene scene, LoadSceneMode loadMode)
        {
            EnsureInstance();
            _instance.OnSceneLoaded(scene, loadMode);
        }

        // Unity does not raise sceneLoaded for the scene the game starts in, so cover that case here.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void FirstScene()
        {
            OnSceneLoadedStatic(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private void Awake()
        {
            Application.runInBackground = true;
            if (_prefsLoaded) return;
            _prefsLoaded = true;
            _mode = (GameMode)Mathf.Clamp(PlayerPrefs.GetInt("GP90.mode", 0), 0, ModeNames.Length - 1);
            _track = Mathf.Clamp(PlayerPrefs.GetInt("GP90.track", 0), 0, GP90Tracks.All.Length - 1);
            _reverse = PlayerPrefs.GetInt("GP90.reverse", 0) == 1;
            _car = Mathf.Clamp(PlayerPrefs.GetInt("GP90.car", 0), 0, GP90Tracks.Cars.Length - 1);
        }

        public static bool InRace { get { return _instance != null && (_instance._phase == Phase.Starting || _instance._phase == Phase.Racing); } }

        private static TrackDef Track { get { return GP90Tracks.All[_track]; } }
        private static CarDef Car { get { return GP90Tracks.Cars[_car]; } }

        // Called after the scene's Awake/OnEnable but before any Start, so before the state machines run.
        private void OnSceneLoaded(Scene scene, LoadSceneMode loadMode)
        {
            if (loadMode != LoadSceneMode.Single || scene.handle == _setupSceneHandle) return;
            _setupSceneHandle = scene.handle;
            Time.timeScale = 1f;
            _phase = Phase.Menu;
            _endStateSince = -1f;
            _raceStartTime = _lapStartTime = _lapTime = -1f;
            _warmupDone = _newRecord = false;
            _lastLapCount = 0;
            _resultText = "";
            _trackProblem = "";
            GP90Practice.Stop();
            _trackRoot = null;
            _uiMapsDisabled = false;

            SetGlobalInt("game_mode", 2);          // 2 = "90s GP mode": no CRT frame, normal post-processing
            SetGlobalBool("transition_out", false);
            SetGlobalBool("loading", false);
            SetGlobalBool("Game Over", false);
            SetGlobalInt("90s_lap_ammount", Track.RaceLaps);

            EnableStandaloneManagers(scene);

            _raceManager = FindFsm(scene, "race manager", "GameManager");
            _timerFsm = FindFsm(scene, "timer countdown", "GameManager");
            _pressStart = FindObject(scene, "press_start_canvas");
            _timerHud = FindObject(scene, "timer", "in_game");
            _pauseMenu = FindFsm(scene, "continue", "PAUSE");
            _pauseQuitPatched = false;

            _loadedReverse = _reverse;
            _loadedTrack = _track;
            _loadedCar = _car;

            GameObject car = FindObject(scene, "race_car_01");
            _carObject = car;
            _lapLine = FindObject(scene, "Player_lap_add_trigger");
            CurvySpline main;
            List<CurvySpline> splines = RaceSplines(scene, out main);
            _mainLine = main;
            if (main != null)
            {
                if (Track.Prefab != null) SetupAddedTrack(scene, splines, main, car);
                if (_reverse) ReverseTrack(splines, main, car);
            }
            if (Car.Prefab != null && car != null) SwapCarBody(car);
            if (car != null) GP90Car.Attach(car);
        }

        // ------------------------------------------------------------------ scene setup

        // The stage expects the Rewired Input Manager and PoolBoss to exist already (they come from
        // earlier scenes in the full game). The scene carries its own copies under the disabled "wip" root.
        private void EnableStandaloneManagers(Scene scene)
        {
            var persistent = new HashSet<string>();
            foreach (GameObject go in gameObject.scene.GetRootGameObjects()) persistent.Add(go.name);
            if (persistent.Contains("wip")) return; // the managers from the first load are still alive

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != "wip") continue;
                foreach (Transform child in root.transform)
                {
                    bool isInput = child.name.Contains("Rewired Input Manager");
                    if (persistent.Contains(child.name) || (isInput && ReInput.isReady)) child.gameObject.SetActive(false);
                }
                root.SetActive(true);
            }
        }

        private static List<CurvySpline> RaceSplines(Scene scene, out CurvySpline main)
        {
            var splines = new List<CurvySpline>();
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (CurvySpline s in root.GetComponentsInChildren<CurvySpline>(true))
                    if (s.name.StartsWith("Race Spline")) splines.Add(s);
            foreach (CurvySpline s in splines) if (!s.IsInitialized) s.Start();
            main = splines.Find(s => s.name == "Race Spline 1") ?? (splines.Count > 0 ? splines[0] : null);
            return splines;
        }

        // Where an object sits relative to the racing line, so it can be put back after the line changes.
        private struct Anchor
        {
            public Transform T;
            public float Tf, Side, Height, Along;
            public Quaternion RelRot;
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude < 0.0001f ? Vector3.forward : v.normalized;
        }

        private static Anchor Capture(CurvySpline line, Transform t)
        {
            var a = new Anchor { T = t };
            if (t == null) return a;
            Vector3 p = t.position;
            a.Tf = line.GetNearestPointTF(p, Space.World);
            Vector3 onLine = line.Interpolate(a.Tf, Space.World);
            Vector3 fwd = Flat(line.GetTangent(a.Tf, Space.World));
            Vector3 d = p - onLine;
            a.Side = Vector3.Dot(d, Vector3.Cross(Vector3.up, fwd));
            a.Along = Vector3.Dot(d, fwd);
            a.Height = d.y;
            a.RelRot = Quaternion.Inverse(Quaternion.LookRotation(fwd)) * t.rotation;
            return a;
        }

        private static void Restore(CurvySpline line, Anchor a)
        {
            if (a.T == null) return;
            Vector3 onLine = line.Interpolate(a.Tf, Space.World);
            Vector3 fwd = Flat(line.GetTangent(a.Tf, Space.World));
            a.T.position = onLine + Vector3.Cross(Vector3.up, fwd) * a.Side + fwd * a.Along + Vector3.up * a.Height;
            a.T.rotation = Quaternion.LookRotation(fwd) * a.RelRot;
        }

        // Reverse = flip the race splines. Everything that follows them (AI cars, lap progress, race position,
        // wrong-way detection, start grid) then runs the other way round without touching the game logic.
        private void ReverseTrack(List<CurvySpline> splines, CurvySpline main, GameObject car)
        {
            Anchor carAnchor = Capture(main, car != null ? car.transform : null);
            foreach (CurvySpline s in splines)
            {
                // keep the first control point first so the start/finish stays where it is
                var cps = new List<CurvySplineSegment>(s.ControlPointsList);
                if (cps.Count < 2) continue;
                int index = 1;
                for (int i = cps.Count - 1; i >= 1; i--) cps[i].transform.SetSiblingIndex(index++);
                s.SyncSplineFromHierarchy();
                s.SetDirtyAll();
                s.Refresh();
            }
            Restore(main, carAnchor); // same grid slot, mirrored to the other side of the line and turned around
        }

        // ------------------------------------------------------------------ added tracks

        // An added track reuses this stage's race logic: the island is hidden, the track prefab is dropped in,
        // and the three race splines are rebuilt along the new road. Car grid, finish line, AI, lap counting
        // and race position all follow the splines.
        private void SetupAddedTrack(Scene scene, List<CurvySpline> splines, CurvySpline main, GameObject car)
        {
            var prefab = Resources.Load<GameObject>(Track.Prefab);
            if (prefab == null) { _trackProblem = "Track prefab missing: " + Track.Prefab + " (run GP90 > Rebuild Added Tracks And Car)"; Debug.LogError("[GP90] " + _trackProblem); return; }

            GameObject lapTrigger = FindObject(scene, "Player_lap_add_trigger");
            Anchor carAnchor = Capture(main, car != null ? car.transform : null);
            Anchor lineAnchor = Capture(main, lapTrigger != null ? lapTrigger.transform : null);
            float islandLength = main.Length;
            Vector3 islandStart = main.Interpolate(0f, Space.World);
            float lineAboveRoad = 1.7f; // the original splines float this far above the road

            // hide the island (keep its lights and sky)
            foreach (string n in new[] { "track_geometry", "ForLightmapping", "probes", "Collisions", "AI_Triggers" })
            {
                GameObject go = FindObject(scene, n);
                if (go != null) go.SetActive(false);
            }
            GameObject intro = FindObject(scene, "intro", "stage");
            if (intro != null) foreach (Camera c in intro.GetComponentsInChildren<Camera>(true)) c.enabled = false;

            GameObject track = Instantiate(prefab);
            _trackRoot = track.transform;
            track.name = prefab.name;
            var data = track.GetComponent<GP90TrackData>();
            float s = Track.Scale;
            track.transform.localScale = Vector3.one * s;
            // put the track's start where the island's start was
            track.transform.position = islandStart - Vector3.up * lineAboveRoad - data.spawnPosition * s;
            Physics.SyncTransforms();

            Vector3 spawn = track.transform.TransformPoint(data.spawnPosition);
            Vector3 forward = Flat(track.transform.TransformDirection(data.spawnForward));
            List<float> halfWidths;
            bool closed;
            List<Vector3> line;
            if (data.aiLine != null && data.aiLine.Length >= 8)
            {
                // a racing line drawn in the track model ("AI track") is used as it is
                var drawn = new List<Vector3>(data.aiLine.Length);
                foreach (Vector3 p in data.aiLine) drawn.Add(track.transform.TransformPoint(p));
                line = GP90Centerline.FromLine(data.road, drawn, spawn, forward, s, out halfWidths);
                closed = line.Count >= 12;
            }
            else line = GP90Centerline.Trace(data.road, spawn, forward, s, out halfWidths, out closed);
            if (!closed || line.Count < 12)
            {
                _trackProblem = "Could not trace a closed lap on " + Track.DisplayName + " (" + line.Count + " points).";
                Debug.LogError("[GP90] " + _trackProblem);
                if (line.Count < 12) return;
            }

            // three lanes: the centre line and one either side, like the original splines
            for (int k = 0; k < splines.Count; k++)
            {
                float lane = splines[k] == main ? 0f : (k % 2 == 1 ? 1f : -1f);
                var pts = new Vector3[line.Count];
                for (int i = 0; i < line.Count; i++)
                {
                    Vector3 tangent = Flat(line[(i + 1) % line.Count] - line[(i - 1 + line.Count) % line.Count]);
                    float offset = lane * Mathf.Clamp(halfWidths[i] * 0.5f, 1.5f * s, 6f * s);
                    Vector3 p = line[i] + Vector3.Cross(Vector3.up, tangent) * offset;
                    // on a banked road the side lanes are higher or lower than the centre: follow the surface
                    RaycastHit hit;
                    if (lane != 0f && data.road.Raycast(new Ray(p + Vector3.up * 10f * s, Vector3.down), out hit, 20f * s)) p = hit.point;
                    pts[i] = p + Vector3.up * lineAboveRoad;
                }
                splines[k].Clear(false);
                splines[k].Add(pts, Space.World);
                splines[k].Closed = true;
                splines[k].SetDirtyAll();
                splines[k].Refresh();
            }

            Restore(main, carAnchor);
            Restore(main, lineAnchor);

            // the per-lap countdown was 50 s for the island: give longer tracks proportionally more
            int seconds = Mathf.CeilToInt(50f * Mathf.Max(1f, main.Length / Mathf.Max(1f, islandLength)));
            if (_timerFsm != null)
            {
                _timerFsm.FsmVariables.GetFsmInt("timer").Value = seconds;
                _timerFsm.FsmVariables.GetFsmInt("remaining time").Value = seconds;
                foreach (FsmState state in _timerFsm.FsmStates)
                    if (state.Name == "update")
                        foreach (FsmStateAction action in state.Actions)
                        {
                            var set = action as SetIntValue;
                            if (set != null) set.intValue.Value = seconds;
                        }
            }

            // menu backdrop (the island's fly-by cameras would look at nothing) and a longer view distance
            Vector3 startPoint = main.Interpolate(0f, Space.World);
            Vector3 startDir = Flat(main.GetTangent(0f, Space.World));
            _menuCamera = new GameObject("GP90MenuCamera");
            var cam = _menuCamera.AddComponent<Camera>();
            cam.depth = 50f;
            cam.farClipPlane = 8000f;
            cam.fieldOfView = 55f;
            cam.transform.position = startPoint - startDir * 45f + Vector3.up * 16f + Vector3.Cross(Vector3.up, startDir) * 10f;
            cam.transform.rotation = Quaternion.LookRotation(startPoint + startDir * 60f - cam.transform.position);
            if (car != null)
                foreach (Camera c in car.GetComponentsInChildren<Camera>(true)) c.farClipPlane = Mathf.Max(c.farClipPlane, 6000f);

            Debug.Log("[GP90] " + Track.DisplayName + ": lap " + main.Length.ToString("0") + " m (island " + islandLength.ToString("0") + " m), "
                      + line.Count + " line points, closed=" + closed + ", lap timer " + seconds + " s");
        }

        // ------------------------------------------------------------------ added car body

        private static Bounds MeshBoundsIn(Transform space, IEnumerable<Transform> roots)
        {
            bool any = false;
            var b = new Bounds();
            foreach (Transform root in roots)
            {
                if (root == null) continue;
                foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    Matrix4x4 m = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    Bounds mb = mf.sharedMesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        Vector3 p = m.MultiplyPoint3x4(corner);
                        if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                    }
                }
            }
            return b;
        }

        // Only the look changes: the new body is fitted over the original car (same length, same wheel height)
        // and the original meshes are hidden. Physics, sounds and effects stay the original car's.
        private void SwapCarBody(GameObject car)
        {
            var prefab = Resources.Load<GameObject>(Car.Prefab);
            Transform pivot = FindChild(car.transform, "body_pivot");
            if (prefab == null || pivot == null) { Debug.LogError("[GP90] Car body missing: " + Car.Prefab); return; }

            var originals = new List<Transform> { pivot.Find("Body") };
            foreach (string w in new[] { "wheel_FR_pivot", "wheel_FL_pivot", "wheel_RL", "wheel_RR" }) originals.Add(FindChild(car.transform, w));
            Bounds target = MeshBoundsIn(pivot, originals);

            GameObject body = Instantiate(prefab, pivot);
            body.name = prefab.name;
            body.transform.localPosition = Vector3.zero;
            body.transform.localRotation = Quaternion.identity;
            body.transform.localScale = Vector3.one;
            Bounds b = MeshBoundsIn(pivot, new[] { body.transform });
            if (b.size.z > 0.01f) body.transform.localScale = Vector3.one * (target.size.z / b.size.z);
            b = MeshBoundsIn(pivot, new[] { body.transform });
            body.transform.localPosition = new Vector3(target.center.x - b.center.x, target.min.y - b.min.y, target.center.z - b.center.z);

            int layer = pivot.gameObject.layer;
            foreach (Transform t in body.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            foreach (Transform root in originals)
                if (root != null)
                    foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                        if (r is MeshRenderer || r is SkinnedMeshRenderer) r.enabled = false;
            GP90WheelRig.Rig(body, pivot, car.transform);
        }

        // ------------------------------------------------------------------ flow

        private void Update()
        {
            if (_raceManager == null) return;
            if (HandlePauseQuit()) return;
            string state = _raceManager.ActiveStateName;

            switch (_phase)
            {
                case Phase.Menu:
                    if (_pressStart != null && _pressStart.activeSelf) _pressStart.SetActive(false);
                    SetUiMaps(false); // stop the original "press start" from skipping the menu
                    if (_autoStart && state == "skip?") { _autoStart = false; StartRace(); }
                    else if (!_autoStart) PollJoystickMenu();
                    break;

                case Phase.Starting:
                case Phase.Racing:
                    ApplyModeRules();
                    if (_phase == Phase.Starting && GetGlobalBool("90s_RaceStart"))
                    {
                        _phase = Phase.Racing;
                        _raceStartTime = Time.time;
                        _lastLapCount = GetGlobalInt("AB_lap_count");
                    }
                    if (_phase == Phase.Racing && _mode == GameMode.HotLap) UpdateHotLap();
                    if (!GP90TuningPanel.IsOpen && Input.GetKeyDown(KeyCode.Escape)) { ReturnToMenu(); break; }

                    // the original flow would now load scenes that are not part of this project
                    bool ended = state != "3" && state != "2" && state != "1" && state != "go" && state != "racing" && state != "skip?";
                    if (ended)
                    {
                        if (_endStateSince < 0f) _endStateSince = Time.unscaledTime;
                        if (Time.unscaledTime - _endStateSince > 2.5f)
                        {
                            _raceManager.enabled = false;
                            if (_resultText.Length == 0)
                                _resultText = GetGlobalBool("Game Over") ? "TIME UP" : "FINISHED  -  POSITION " + GetGlobalInt("AB_race_position");
                            _phase = Phase.Finished;
                        }
                    }
                    break;

                case Phase.Finished:
                    if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace)) ReturnToMenu();
                    else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space) || AnyJoystickButtonDown(0)) Restart();
                    break;
            }
        }

        private void StartRace()
        {
            PlayerPrefs.SetInt("GP90.mode", (int)_mode);
            PlayerPrefs.SetInt("GP90.track", _track);
            PlayerPrefs.SetInt("GP90.reverse", _reverse ? 1 : 0);
            PlayerPrefs.SetInt("GP90.car", _car);
            PlayerPrefs.Save();

            // track, direction and car are set up before the stage starts, so a change needs a reload first
            if (SceneManager.GetActiveScene().name != Track.SceneName || _loadedTrack != _track || _loadedReverse != _reverse || _loadedCar != _car)
            {
                _autoStart = true;
                ReloadStage(Track.SceneName);
                return;
            }
            if (_raceManager.ActiveStateName != "skip?") { _autoStart = true; return; } // intro still setting up

            SetUiMaps(true);
            _phase = Phase.Starting;
            if (_menuCamera != null) Destroy(_menuCamera);
            if (_mode == GameMode.HotLap || _mode == GameMode.Practice) RemoveOpponents();
            if (_mode == GameMode.Practice && _mainLine != null && _carObject != null)
                GP90Practice.Begin(gameObject, _mainLine, _lapLine != null ? _lapLine.transform : null, _trackRoot, _carObject.transform,
                                   Track.DisplayName + (_reverse ? " reverse" : ""), BestKey(_track, _reverse));
            ApplyModeRules();
            _raceManager.SendEvent("FINISHED"); // same as pressing start on the original title screen
        }

        // The pause menu's QUIT would load the full game's transition scene, which is not in this project.
        // That sequence is switched off; reaching it returns to this game's menu instead.
        private bool HandlePauseQuit()
        {
            if (_pauseMenu == null) return false;
            // switch off the whole original quit sequence (pool reset, loading flag, transition effect, scene load)
            if (!_pauseQuitPatched && _pauseMenu.Fsm.Initialized)
                foreach (FsmState s in _pauseMenu.FsmStates)
                    if ((s.Name == "challenge" || s.Name == "arcade") && s.Actions != null)
                    {
                        foreach (FsmStateAction a in s.Actions) a.Enabled = false;
                        _pauseQuitPatched = true;
                    }
            string active = _pauseMenu.ActiveStateName;
            if (active != "game_mode" && active != "challenge" && active != "arcade") return false;
            ReturnToMenu();
            return true;
        }

        // Hot Lap is driven on an empty track: stop the AI drivers and put their cars back in the pool.
        private void RemoveOpponents()
        {
            Scene scene = SceneManager.GetActiveScene();
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name.StartsWith("AI_SplineTarget")) t.gameObject.SetActive(false);

            var cars = new List<Transform>();
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (t.name.StartsWith("AI_car") && t.name.Contains("(Clone")) cars.Add(t);
            foreach (Transform aiCar in cars)
                if (aiCar != null && aiCar.gameObject.activeInHierarchy) DarkTonic.PoolBoss.PoolBoss.Despawn(aiCar);

            GameObject position = FindObject(scene, "position", "in_game"); // race position means nothing alone
            if (position != null) position.SetActive(false);
        }

        // Same clean-up the original does before it leaves the stage.
        private static void ReloadStage(string sceneName)
        {
            if (DarkTonic.PoolBoss.PoolBoss.IsReady) DarkTonic.PoolBoss.PoolBoss.DespawnAllPrefabs();
            SceneManager.LoadScene(sceneName);
        }

        private void Restart()
        {
            _autoStart = true;
            ReloadStage(Track.SceneName);
        }

        private void ReturnToMenu()
        {
            _autoStart = false;
            ReloadStage(Track.SceneName);
        }

        private void ApplyModeRules()
        {
            if (_mode == GameMode.Race)
            {
                SetGlobalInt("90s_lap_ammount", GP90Tracks.All[_loadedTrack].RaceLaps);
                return;
            }
            // Free Run and Hot Lap: no countdown timer, no lap limit
            if (_timerFsm != null && _timerFsm.enabled) _timerFsm.enabled = false;
            if (_timerHud != null && _timerHud.activeSelf) _timerHud.SetActive(false);
            SetGlobalInt("90s_lap_ammount", 99);
        }

        private void UpdateHotLap()
        {
            int laps = GetGlobalInt("AB_lap_count");
            if (laps == _lastLapCount) return;
            bool crossedLine = laps > _lastLapCount;
            _lastLapCount = laps;
            if (!crossedLine || _lapTime >= 0f) return;

            if (!_warmupDone)
            {
                // crossing the line straight off the grid does not count as the warm-up lap
                if (Time.time - _raceStartTime < LaunchCrossingWindow) return;
                _warmupDone = true;
                _lapStartTime = Time.time;
                return;
            }

            _lapTime = Time.time - _lapStartTime;
            string key = BestKey(_loadedTrack, _loadedReverse);
            float best = PlayerPrefs.GetFloat(key, -1f);
            _newRecord = best < 0f || _lapTime < best;
            if (_newRecord) { PlayerPrefs.SetFloat(key, _lapTime); PlayerPrefs.Save(); }
            _resultText = "LAP TIME  " + FormatTime(_lapTime) + (_newRecord ? "   NEW BEST!" : "   (best " + FormatTime(best) + ")");
            _phase = Phase.Finished;
        }

        private static string BestKey(int track, bool reverse)
        {
            TrackDef t = GP90Tracks.All[track];
            string id = t.Prefab != null ? t.Prefab.Replace('/', '.') : t.SceneName;
            return "GP90.best." + id + (reverse ? ".rev" : ".fwd");
        }

        private static string FormatTime(float t)
        {
            if (t < 0f) return "--:--.---";
            int m = (int)(t / 60f);
            return m + ":" + (t - m * 60f).ToString("00.000");
        }

        // ------------------------------------------------------------------ input helpers

        private void SetUiMaps(bool enabled)
        {
            if (!ReInput.isReady || _uiMapsDisabled == !enabled) return;
            foreach (Player p in ReInput.players.Players) p.controllers.maps.SetMapsEnabled(enabled, "UI");
            _uiMapsDisabled = !enabled;
        }

        private static bool AnyJoystickButtonDown(int button)
        {
            if (!ReInput.isReady) return false;
            foreach (Joystick j in ReInput.controllers.Joysticks)
                if (j.buttonCount > button && j.GetButtonDown(button)) return true;
            return false;
        }

        private void PollJoystickMenu()
        {
            if (!ReInput.isReady) return;
            if (AnyJoystickButtonDown(0)) { StartRace(); return; }
            float x = 0f, y = 0f;
            foreach (Joystick j in ReInput.controllers.Joysticks)
            {
                if (j.axisCount > 0 && Mathf.Abs(j.GetAxis(0)) > Mathf.Abs(x)) x = j.GetAxis(0);
                if (j.axisCount > 1 && Mathf.Abs(j.GetAxis(1)) > Mathf.Abs(y)) y = j.GetAxis(1);
            }
            if (Mathf.Abs(x) < 0.6f && Mathf.Abs(y) < 0.6f) { _axisRepeatAt = 0f; return; }
            if (Time.unscaledTime < _axisRepeatAt) return;
            _axisRepeatAt = Time.unscaledTime + 0.25f;
            if (Mathf.Abs(y) >= Mathf.Abs(x)) MoveRow(y > 0f ? -1 : 1);
            else ChangeValue(x > 0f ? 1 : -1);
        }

        private void MoveRow(int delta) { _row = (_row + delta + RowCount) % RowCount; }

        private void ChangeValue(int delta)
        {
            if (_row == 0) _mode = (GameMode)(((int)_mode + delta + ModeNames.Length) % ModeNames.Length);
            else if (_row == 1) _track = (_track + delta + GP90Tracks.All.Length) % GP90Tracks.All.Length;
            else if (_row == 2) _reverse = !_reverse;
            else if (_row == 3) _car = (_car + delta + GP90Tracks.Cars.Length) % GP90Tracks.Cars.Length;
        }

        // ------------------------------------------------------------------ drawing

        private GUIStyle _title, _label, _value, _hint, _big;

        private void EnsureStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 84, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _label = new GUIStyle(GUI.skin.label) { fontSize = 38, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _value = new GUIStyle(GUI.skin.label) { fontSize = 38, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _hint = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _big = new GUIStyle(GUI.skin.label) { fontSize = 64, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        }

        private void OnGUI()
        {
            if (_raceManager == null) return;
            EnsureStyles();
            // lay everything out on a 1920x1080 canvas, centred, whatever the real resolution is
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1920f * scale) * 0.5f, 0f, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

            if (_phase == Phase.Menu && !_autoStart) DrawMenu();
            else if (_phase == Phase.Racing && _mode == GameMode.HotLap) DrawHotLapHud();
            else if (_phase == Phase.Finished) DrawResult();
        }

        private static void Shadowed(Rect r, string text, GUIStyle style, Color color)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.85f);
            GUI.Label(new Rect(r.x + 3f, r.y + 3f, r.width, r.height), text, style);
            GUI.color = color;
            GUI.Label(r, text, style);
            GUI.color = Color.white;
        }

        private static void Panel(Rect r)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.62f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private void DrawMenu()
        {
            Event e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.UpArrow) { MoveRow(-1); e.Use(); }
                else if (e.keyCode == KeyCode.DownArrow) { MoveRow(1); e.Use(); }
                else if (e.keyCode == KeyCode.LeftArrow) { ChangeValue(-1); e.Use(); }
                else if (e.keyCode == KeyCode.RightArrow) { ChangeValue(1); e.Use(); }
                else if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Space) { e.Use(); StartRace(); return; }
            }

            Color gold = new Color(1f, 0.85f, 0.2f);
            Panel(new Rect(460f, 110f, 1000f, 860f));
            Shadowed(new Rect(460f, 125f, 1000f, 110f), "90s GP", _title, gold);

            string[] labels = { "MODE", "TRACK", "DIRECTION", "CAR" };
            string[] values = { ModeNames[(int)_mode], Track.DisplayName.ToUpperInvariant(), _reverse ? "REVERSE" : "NORMAL", Car.DisplayName.ToUpperInvariant() };
            for (int i = 0; i < labels.Length; i++)
            {
                float y = 265f + i * 85f;
                Color c = _row == i ? gold : Color.white;
                Shadowed(new Rect(540f, y, 300f, 70f), labels[i], _label, c);
                if (GUI.Button(new Rect(860f, y + 5f, 60f, 60f), "<")) { _row = i; ChangeValue(-1); }
                Shadowed(new Rect(930f, y, 380f, 70f), values[i], _value, c);
                if (GUI.Button(new Rect(1320f, y + 5f, 60f, 60f), ">")) { _row = i; ChangeValue(1); }
            }

            if (GUI.Button(new Rect(760f, 625f, 400f, 80f), "")) { StartRace(); return; }
            Shadowed(new Rect(760f, 625f, 400f, 80f), "START", _value, _row == RowCount - 1 ? gold : Color.white);

            string hint = ModeHints[(int)_mode];
            if (_mode == GameMode.Race) hint += "  " + Track.RaceLaps + " laps.";
            if (_mode == GameMode.HotLap || _mode == GameMode.Practice) hint += "\nBest: " + FormatTime(PlayerPrefs.GetFloat(BestKey(_track, _reverse), -1f));
            Shadowed(new Rect(500f, 720f, 920f, 80f), hint, _hint, Color.white);
            if (_trackProblem.Length > 0) Shadowed(new Rect(500f, 795f, 920f, 60f), _trackProblem, _hint, new Color(1f, 0.4f, 0.3f));
            Shadowed(new Rect(500f, 860f, 920f, 80f),
                "Menu: arrows + Enter (or mouse / gamepad)\nDrive: steer Left/Right   accelerate R   brake E   handbrake W   pause Space   car setup Q   menu Esc",
                _hint, new Color(0.8f, 0.8f, 0.8f));
        }

        private void DrawHotLapHud()
        {
            string text = !_warmupDone ? "WARM-UP LAP" : "HOT LAP  " + FormatTime(Time.time - _lapStartTime);
            Panel(new Rect(660f, 30f, 600f, 90f));
            Shadowed(new Rect(660f, 30f, 600f, 90f), text, _value, _warmupDone ? new Color(1f, 0.85f, 0.2f) : Color.white);
        }

        private void DrawResult()
        {
            Panel(new Rect(360f, 380f, 1200f, 300f));
            Shadowed(new Rect(360f, 400f, 1200f, 120f), _resultText, _big, _newRecord ? new Color(1f, 0.85f, 0.2f) : Color.white);
            Shadowed(new Rect(360f, 560f, 1200f, 80f), "Enter: try again        Esc: menu", _hint, Color.white);
        }

        // ------------------------------------------------------------------ lookups

        private static PlayMakerFSM FindFsm(Scene scene, string fsmName, string objectName)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (PlayMakerFSM f in root.GetComponentsInChildren<PlayMakerFSM>(true))
                    if (f.FsmName == fsmName && f.gameObject.name == objectName) return f;
            return null;
        }

        private static GameObject FindObject(Scene scene, string name, string parentName = null)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name && (parentName == null || (t.parent != null && t.parent.name == parentName))) return t.gameObject;
            return null;
        }

        private static Transform FindChild(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static void SetGlobalInt(string name, int value)
        {
            FsmInt v = FsmVariables.GlobalVariables.FindFsmInt(name);
            if (v != null) v.Value = value;
        }

        private static int GetGlobalInt(string name)
        {
            FsmInt v = FsmVariables.GlobalVariables.FindFsmInt(name);
            return v != null ? v.Value : 0;
        }

        private static void SetGlobalBool(string name, bool value)
        {
            FsmBool v = FsmVariables.GlobalVariables.FindFsmBool(name);
            if (v != null) v.Value = value;
        }

        private static bool GetGlobalBool(string name)
        {
            FsmBool v = FsmVariables.GlobalVariables.FindFsmBool(name);
            return v != null && v.Value;
        }
    }
}
