using System.Collections.Generic;
using System.IO;
using FluffyUnderware.Curvy;
using UnityEngine;

namespace GP90
{
    /// <summary>
    /// Practice mode: drive a track alone with no timer and no lap limit, with continuous lap times and tools for
    /// checking a track: T puts the car back on the track, F marks a spot (screenshot + position in a notes file),
    /// C shows the collision walls.
    /// Laps are timed from the car's progress along the racing line, not from the original lap counter (which
    /// stops at lap 10). A lap driven partly backwards, or with a reset, is not timed.
    /// </summary>
    public class GP90Practice : MonoBehaviour
    {
        private static GP90Practice _inst;
        public static bool Active { get { return _inst != null && _inst._active; } }

        private bool _active;
        private CurvySpline _line;
        private Transform _track;      // added track root, or null on the island
        private Transform _car;
        private string _trackName, _bestKey;
        private readonly List<KeyValuePair<Rigidbody, Vector3>> _bodies = new List<KeyValuePair<Rigidbody, Vector3>>();

        private float _lineTf, _prevProgress = -1f;
        private bool _halfway, _invalid;
        private float _lapStart = -1f, _last = -1f, _best = -1f, _sessionBest = -1f;
        private int _laps;

        private int _marks;
        private string _toast = "";
        private float _toastUntil;
        private bool _showWalls;
        private readonly List<GameObject> _overlays = new List<GameObject>();
        private Material _wallMaterial;
        private GUIStyle _big, _small;

        public static void Begin(GameObject host, CurvySpline line, Transform lapLine, Transform track, Transform car, string trackName, string bestKey)
        {
            if (_inst == null) _inst = host.GetComponent<GP90Practice>();
            if (_inst == null) _inst = host.AddComponent<GP90Practice>();
            _inst.Setup(line, lapLine, track, car, trackName, bestKey);
        }

        public static void Stop()
        {
            if (_inst == null) return;
            _inst._active = false;
            _inst.ClearOverlays();
        }

        private void Setup(CurvySpline line, Transform lapLine, Transform track, Transform car, string trackName, string bestKey)
        {
            ClearOverlays();
            _line = line; _track = track; _car = car; _trackName = trackName; _bestKey = bestKey;
            _lineTf = lapLine != null ? line.GetNearestPointTF(lapLine.position, Space.World) : 0f;
            _prevProgress = -1f; _halfway = _invalid = false;
            _lapStart = _last = _sessionBest = -1f; _laps = 0; _marks = 0; _showWalls = false; _toast = "";
            _best = PlayerPrefs.GetFloat(bestKey, -1f);
            // the car's physics bodies, with where they sit relative to the car, to put them back on the track
            _bodies.Clear();
            foreach (Rigidbody rb in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
                if (rb.transform.IsChildOf(car) || (rb.name == "SphereRB" && rb.gameObject.layer == LayerMask.NameToLayer("player")))
                    _bodies.Add(new KeyValuePair<Rigidbody, Vector3>(rb, car.InverseTransformPoint(rb.position)));
            _active = true;
        }

        private void Update()
        {
            if (!_active || _car == null || _line == null || GP90TuningPanel.IsOpen || Time.timeScale == 0f) return;

            float tf = _line.GetNearestPointTF(_car.position, Space.World);
            float progress = Mathf.Repeat(tf - _lineTf, 1f);
            if (_prevProgress >= 0f)
            {
                float d = progress - _prevProgress;
                if (d < -0.5f) CrossedLine();                              // over the line, the right way
                else if (d > 0.5f) { _invalid = true; Toast("Wrong way over the line: lap not timed"); }
            }
            if (progress > 0.4f && progress < 0.6f) _halfway = true;
            _prevProgress = progress;

            if (Input.GetKeyDown(KeyCode.T)) ResetToTrack(tf);
            if (Input.GetKeyDown(KeyCode.F)) MarkSpot();
            if (Input.GetKeyDown(KeyCode.C)) ToggleWalls();
        }

        private void CrossedLine()
        {
            if (_lapStart >= 0f && _halfway && !_invalid)
            {
                _last = Time.time - _lapStart;
                _laps++;
                if (_sessionBest < 0f || _last < _sessionBest) _sessionBest = _last;
                if (_best < 0f || _last < _best)
                {
                    _best = _last;
                    PlayerPrefs.SetFloat(_bestKey, _best);
                    PlayerPrefs.Save();
                    Toast("New best lap!");
                }
            }
            _lapStart = Time.time;
            _halfway = _invalid = false;
        }

        // Back onto the racing line at the nearest point, facing the driving direction, standing still.
        private void ResetToTrack(float tf)
        {
            Vector3 pos = _line.Interpolate(tf, Space.World);
            Vector3 fwd = _line.GetTangent(tf, Space.World);
            fwd.y = 0f;
            Quaternion rot = Quaternion.LookRotation(fwd.sqrMagnitude > 0.0001f ? fwd.normalized : _car.forward);
            _car.SetPositionAndRotation(pos + Vector3.up * 0.3f, rot);
            Physics.SyncTransforms();
            foreach (var kv in _bodies)
            {
                if (kv.Key == null) continue;
                kv.Key.position = _car.TransformPoint(kv.Value);
                if (kv.Key.transform.IsChildOf(_car)) kv.Key.rotation = kv.Key.transform.rotation;
                if (!kv.Key.isKinematic) { kv.Key.linearVelocity = Vector3.zero; kv.Key.angularVelocity = Vector3.zero; }
            }
            _invalid = true;
            Toast("Back on the track (this lap is not timed)");
        }

        // A spot to look at in the track model: screenshot plus one line in GP90_track_notes/notes.txt.
        private void MarkSpot()
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "GP90_track_notes"));
            Directory.CreateDirectory(dir);
            _marks++;
            string stamp = System.DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            string shot = _trackName + "_" + stamp + "_" + _marks + ".png";
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, shot));
            float kmh = GP90Car.Player != null ? GP90Car.Player.Kmph : 0f;
            string line = stamp + "  " + _trackName + "  mark " + _marks + "  " + ModelPosition() + "  speed " + kmh.ToString("0") + " km/h  " + shot;
            File.AppendAllText(Path.Combine(dir, "notes.txt"), line + System.Environment.NewLine);
            Toast("Marked spot " + _marks + " (" + dir + ")");
        }

        // Position in the track model's own coordinates. For tracks made from a .glb or .blend these are
        // Blender's X, Y, Z (glTF turns Blender's Z-up into Y-up and Unity mirrors X).
        private string ModelPosition()
        {
            if (_car == null) return "";
            if (_track == null) return "world " + _car.position.ToString("0.0");
            Vector3 m = _track.InverseTransformPoint(_car.position);
            return "Blender X " + (-m.x).ToString("0.0") + "  Y " + (-m.z).ToString("0.0") + "  Z " + m.y.ToString("0.0");
        }

        private void ToggleWalls()
        {
            _showWalls = !_showWalls;
            if (!_showWalls) { ClearOverlays(); Toast("Walls hidden"); return; }
            if (_wallMaterial == null)
            {
                _wallMaterial = new Material(Shader.Find("Universal Render Pipeline/Simple Lit"));
                _wallMaterial.SetColor("_BaseColor", new Color(1f, 0.15f, 0.1f));
                _wallMaterial.SetFloat("_Cull", 0f);
            }
            int n = 0;
            foreach (MeshCollider c in FindObjectsByType<MeshCollider>(FindObjectsSortMode.None))
            {
                if (!c.CompareTag("wall") || c.sharedMesh == null) continue;
                var go = new GameObject("GP90WallOverlay");
                go.transform.SetParent(c.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = c.sharedMesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = _wallMaterial;
                _overlays.Add(go);
                n++;
            }
            Toast(n > 0 ? "Collision walls shown in red (C to hide)" : "No wall colliders found");
        }

        private void ClearOverlays()
        {
            foreach (GameObject go in _overlays) if (go != null) Destroy(go);
            _overlays.Clear();
        }

        private void Toast(string text) { _toast = text; _toastUntil = Time.unscaledTime + 3f; }

        private static string Fmt(float t)
        {
            if (t < 0f) return "--:--.---";
            int m = (int)(t / 60f);
            return m + ":" + (t - m * 60f).ToString("00.000");
        }

        private void OnGUI()
        {
            if (!_active || GP90TuningPanel.IsOpen) return;
            if (_big == null)
            {
                _big = new GUIStyle(GUI.skin.label) { fontSize = 38, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                _small = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.MiddleLeft };
            }
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1920f * scale) * 0.5f, 0f, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

            string current = _lapStart < 0f ? "cross the line to start timing" : (_invalid ? "not timed" : Fmt(Time.time - _lapStart));
            Box(new Rect(560f, 25f, 800f, 120f));
            Label(new Rect(560f, 30f, 800f, 55f), "PRACTICE   LAP " + (_laps + 1) + "   " + current, _big, _invalid ? new Color(1f, 0.6f, 0.4f) : Color.white);
            Label(new Rect(560f, 85f, 800f, 55f), "LAST " + Fmt(_last) + "    SESSION " + Fmt(_sessionBest) + "    BEST " + Fmt(_best), _big, new Color(1f, 0.85f, 0.2f));

            Box(new Rect(20f, 960f, 1880f, 100f));
            Label(new Rect(40f, 965f, 1840f, 40f), ModelPosition() + "     " + (GP90Car.Player != null ? GP90Car.Player.Kmph.ToString("0") : "0") + " km/h", _small, Color.white);
            Label(new Rect(40f, 1005f, 1840f, 45f), "T: back on track     F: mark this spot (screenshot + position)     C: show/hide collision walls     Q: car setup     Esc: menu", _small, new Color(0.85f, 0.85f, 0.85f));

            if (Time.unscaledTime < _toastUntil)
            {
                Box(new Rect(460f, 160f, 1000f, 60f));
                Label(new Rect(460f, 160f, 1000f, 60f), _toast, _big, Color.white);
            }
        }

        private static void Box(Rect r)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private static void Label(Rect r, string text, GUIStyle style, Color color)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.85f);
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, style);
            GUI.color = color;
            GUI.Label(r, text, style);
            GUI.color = Color.white;
        }
    }
}
