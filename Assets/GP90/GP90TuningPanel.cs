using System.Collections.Generic;
using Rewired;
using UnityEngine;

namespace GP90
{
    /// <summary>
    /// In-race handling panel. Q opens and closes it; the game is paused while it is open.
    /// Input is polled directly (keys and mouse), not through GUI events, so it works whatever the game
    /// does with its own UI. Arrows: Up/Down pick a row, Left/Right change it (hold to repeat), Enter presses
    /// a button. Mouse: click or drag a slider, click a button. Changes are saved when the panel closes.
    /// </summary>
    public class GP90TuningPanel : MonoBehaviour
    {
        public static bool IsOpen { get; private set; }

        private const float Left = 400f, LabelW = 330f, SliderX = 740f, SliderW = 520f, ValueX = 1270f;
        private const float SetupY = 130f, FirstRowY = 258f, RowH = 46f;

        private float _savedTimeScale = 1f;
        private bool _savedAudioPause, _savedCursorVisible;
        private CursorLockMode _savedCursorLock;
        private readonly List<ControllerMap> _disabledMaps = new List<ControllerMap>();

        private int _row;          // 0 = setup, 1..N = settings, N+1.. = buttons
        private int _dragRow = -1; // slider being dragged with the mouse
        private KeyCode _heldKey;
        private float _repeatAt, _heldSince;
        private Vector2 _lastMouse;
        private GUIStyle _title, _label, _value, _hint, _small, _buttonText;

        private static int SettingCount { get { return GP90Tuning.Settings.Length; } }
        private static readonly string[] Buttons = { "My defaults", "Original feel", "Resume (Q)" };
        private static int ButtonRow(int i) { return 1 + SettingCount + i; }
        private static int RowCount { get { return 1 + SettingCount + Buttons.Length; } }
        private static float ButtonsY { get { return FirstRowY + SettingCount * RowH + 50f; } }
        private static Rect ButtonRect(int i) { return new Rect(i == 2 ? 1260f : 400f + i * 290f, ButtonsY, i == 2 ? 260f : 270f, 56f); }
        private static Rect SetupRect(int i) { return new Rect(i == 0 ? 700f : 1110f, SetupY, i == 0 ? 400f : 410f, 50f); }
        private static Rect SliderRect(int i) { return new Rect(SliderX, FirstRowY + i * RowH + 8f, SliderW, 30f); }

        // ------------------------------------------------------------------ open / close

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Q))
            {
                if (IsOpen) Close();
                else if (GP90Game.InRace) Open();
                return;
            }
            if (!IsOpen) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
            Cursor.visible = true;                 // the game may hide it again; keep it usable
            Cursor.lockState = CursorLockMode.None;
            PollKeys();
            PollMouse();
        }

        private void Open()
        {
            IsOpen = true;
            _savedTimeScale = Time.timeScale;
            _savedAudioPause = AudioListener.pause;
            _savedCursorVisible = Cursor.visible;
            _savedCursorLock = Cursor.lockState;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            _dragRow = -1;
            _heldKey = KeyCode.None;
            // keep the game's own controls (pause menu, steering) from reacting while the panel is used
            _disabledMaps.Clear();
            if (ReInput.isReady)
                foreach (Player p in ReInput.players.AllPlayers)
                    foreach (ControllerMap m in p.controllers.maps.GetAllMaps())
                        if (m.enabled) { m.enabled = false; _disabledMaps.Add(m); }
        }

        private void Close()
        {
            IsOpen = false;
            _dragRow = -1;
            GP90Tuning.Current.Save();
            Time.timeScale = _savedTimeScale;
            AudioListener.pause = _savedAudioPause;
            Cursor.visible = _savedCursorVisible;
            Cursor.lockState = _savedCursorLock;
            foreach (ControllerMap m in _disabledMaps) if (m != null) m.enabled = true;
            _disabledMaps.Clear();
        }

        private void OnDisable()
        {
            if (IsOpen) Close();
        }

        // ------------------------------------------------------------------ input

        private static readonly KeyCode[] RepeatKeys = { KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.LeftArrow, KeyCode.RightArrow };

        private void PollKeys()
        {
            foreach (KeyCode k in RepeatKeys)
                if (Input.GetKeyDown(k)) { _heldKey = k; _heldSince = Time.unscaledTime; _repeatAt = Time.unscaledTime + 0.35f; Press(k); }
            if (_heldKey != KeyCode.None)
            {
                if (!Input.GetKey(_heldKey)) _heldKey = KeyCode.None;
                else if (Time.unscaledTime >= _repeatAt)
                {
                    // repeat, faster the longer the key is held
                    _repeatAt = Time.unscaledTime + (Time.unscaledTime - _heldSince > 1.5f ? 0.03f : 0.08f);
                    Press(_heldKey);
                }
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Activate(_row);
        }

        private void Press(KeyCode k)
        {
            if (k == KeyCode.UpArrow) _row = (_row - 1 + RowCount) % RowCount;
            else if (k == KeyCode.DownArrow) _row = (_row + 1) % RowCount;
            else Change(_row, k == KeyCode.RightArrow ? 1 : -1);
        }

        private void Change(int row, int dir)
        {
            GP90Tuning t = GP90Tuning.Current;
            if (row == 0) { t.BrakeMode = t.BrakeMode == GP90Tuning.DriftBrake ? GP90Tuning.BrakeAndHandbrake : GP90Tuning.DriftBrake; return; }
            if (row > SettingCount) return;
            GP90Tuning.Setting s = GP90Tuning.Settings[row - 1];
            if (!Active(s, t)) return;
            s.Set(t, Snap(s, s.Get(t) + dir * s.Step));
        }

        private void Activate(int row)
        {
            GP90Tuning t = GP90Tuning.Current;
            if (row == ButtonRow(0)) { int mode = t.BrakeMode; t.CopyFrom(new GP90Tuning()); t.BrakeMode = mode; }
            else if (row == ButtonRow(1)) t.CopyFrom(GP90Tuning.Original);
            else if (row == ButtonRow(2)) Close();
            else if (row == 0) Change(0, 1);
        }

        private static Vector2 MouseOnCanvas()
        {
            float scale = Screen.height / 1080f;
            float offsetX = (Screen.width - 1920f * scale) * 0.5f;
            Vector3 m = Input.mousePosition;
            return new Vector2((m.x - offsetX) / scale, (Screen.height - m.y) / scale);
        }

        private void PollMouse()
        {
            GP90Tuning t = GP90Tuning.Current;
            Vector2 p = MouseOnCanvas();

            if (Input.GetMouseButtonDown(0))
            {
                if (SetupRect(0).Contains(p)) { t.BrakeMode = GP90Tuning.DriftBrake; _row = 0; }
                else if (SetupRect(1).Contains(p)) { t.BrakeMode = GP90Tuning.BrakeAndHandbrake; _row = 0; }
                for (int i = 0; i < Buttons.Length; i++)
                    if (ButtonRect(i).Contains(p)) { _row = ButtonRow(i); Activate(_row); return; }
                for (int i = 0; i < SettingCount; i++)
                {
                    Rect r = SliderRect(i);
                    r.xMin -= 12f; r.xMax += 12f; // a little slack at the ends
                    if (r.Contains(p) && Active(GP90Tuning.Settings[i], t)) { _dragRow = i; _row = i + 1; }
                }
            }
            if (!Input.GetMouseButton(0)) _dragRow = -1;
            if (_dragRow >= 0)
            {
                GP90Tuning.Setting s = GP90Tuning.Settings[_dragRow];
                float f = Mathf.Clamp01((p.x - SliderX) / SliderW);
                s.Set(t, Snap(s, Mathf.Lerp(s.Min, s.Max, f)));
            }
            else if ((p - _lastMouse).sqrMagnitude > 1f || Input.GetMouseButtonDown(0))
            {
                // moving the mouse over a row selects it, so the hint below explains it
                for (int i = 0; i < SettingCount; i++)
                    if (new Rect(Left, FirstRowY + i * RowH, 1120f, RowH).Contains(p)) _row = i + 1;
            }
            _lastMouse = p;
        }

        private static float Snap(GP90Tuning.Setting s, float v)
        {
            return Mathf.Clamp(s.Min + Mathf.Round((v - s.Min) / s.Step) * s.Step, s.Min, s.Max);
        }

        private static bool Active(GP90Tuning.Setting s, GP90Tuning t)
        {
            return s.OnlyMode < 0 || s.OnlyMode == t.BrakeMode;
        }

        // ------------------------------------------------------------------ drawing only

        private void EnsureStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 44, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
            _label = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleLeft };
            _value = new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            _hint = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.UpperLeft, wordWrap = true };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.MiddleLeft };
            _buttonText = new GUIStyle(GUI.skin.label) { fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        }

        private void OnGUI()
        {
            if (!IsOpen || Event.current.type != EventType.Repaint) return;
            EnsureStyles();
            GUI.depth = -100;
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1920f * scale) * 0.5f, 0f, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

            GP90Tuning t = GP90Tuning.Current;
            Color gold = new Color(1f, 0.85f, 0.2f);
            Color dim = new Color(0.5f, 0.5f, 0.5f);
            Color soft = new Color(0.85f, 0.85f, 0.85f);
            Fill(new Rect(360f, 40f, 1200f, 1000f), new Color(0f, 0f, 0f, 0.85f));
            Text(new Rect(Left, 55f, 800f, 60f), "CAR SETUP", _title, gold);
            Text(new Rect(1000f, 55f, 520f, 60f), "Q: back to the race   (paused)", _small, soft);

            // setup switch
            bool setupB = t.BrakeMode == GP90Tuning.BrakeAndHandbrake;
            Text(new Rect(Left, SetupY, 300f, 50f), "Brake setup", _label, _row == 0 ? gold : Color.white);
            DrawButton(SetupRect(0), "A: Drift brake", !setupB, _row == 0 && !setupB);
            DrawButton(SetupRect(1), "B: Brake + handbrake", setupB, _row == 0 && setupB);
            Text(new Rect(Left, SetupY + 58f, 1120f, 66f), setupB
                ? "E brakes like a normal brake: press too hard (or hold the key too long) and the wheels lock and stop steering. Drift with the handbrake: W (pad: B) + steer above the drift speed."
                : "E is brake and drift in one: above the drift speed, E + steer starts a drift. The harder you brake (or the longer you hold E), the wider the drift angle.", _hint, soft);

            // settings
            for (int i = 0; i < SettingCount; i++)
            {
                GP90Tuning.Setting s = GP90Tuning.Settings[i];
                bool active = Active(s, t);
                bool selected = _row == i + 1;
                float y = FirstRowY + i * RowH;
                if (selected) Fill(new Rect(Left - 20f, y, 1160f, RowH - 2f), new Color(1f, 0.85f, 0.2f, 0.12f));
                Color c = !active ? dim : selected ? gold : Color.white;
                Text(new Rect(Left, y, LabelW, 44f), s.Label, _label, c);
                Rect bar = SliderRect(i);
                float f = Mathf.InverseLerp(s.Min, s.Max, s.Get(t));
                Fill(new Rect(bar.x, bar.y + 11f, bar.width, 8f), new Color(1f, 1f, 1f, active ? 0.25f : 0.1f));
                Fill(new Rect(bar.x, bar.y + 11f, bar.width * f, 8f), active ? (selected ? gold : new Color(0.75f, 0.75f, 0.75f)) : dim);
                Fill(new Rect(bar.x + bar.width * f - 7f, bar.y + 3f, 14f, 24f), active ? (selected ? gold : Color.white) : dim);
                Text(new Rect(ValueX, y, 250f, 44f), s.Get(t).ToString(s.Format), _value, c);
            }

            // hint for the selected row
            float hy = FirstRowY + SettingCount * RowH + 4f;
            string hint = _row == 0 ? "Left/Right or click switches between the two setups."
                        : _row <= SettingCount ? GP90Tuning.Settings[_row - 1].Hint
                        : "Enter or click.";
            Text(new Rect(Left, hy, 1120f, 40f), hint, _hint, soft);

            for (int i = 0; i < Buttons.Length; i++) DrawButton(ButtonRect(i), Buttons[i], false, _row == ButtonRow(i));

            GP90Car car = GP90Car.Player;
            if (car != null)
            {
                string state = car.Drifting ? "DRIFTING" : car.Locked ? "WHEELS LOCKED" : "";
                Text(new Rect(980f, ButtonsY + 8f, 280f, 44f), car.Kmph.ToString("0") + " km/h  " + state, _small, soft);
            }
            Text(new Rect(Left, 990f, 1120f, 40f), "Up/Down: pick   Left/Right: change (hold to repeat)   Enter: press button   Mouse: click or drag", _small, dim);
        }

        private void DrawButton(Rect r, string text, bool on, bool selected)
        {
            Fill(r, on ? new Color(1f, 0.85f, 0.2f, 0.85f) : new Color(1f, 1f, 1f, selected ? 0.3f : 0.15f));
            if (selected) Outline(r, new Color(1f, 0.85f, 0.2f));
            Text(r, text, _buttonText, on ? Color.black : Color.white);
        }

        private static void Text(Rect r, string text, GUIStyle style, Color color)
        {
            GUI.color = color;
            GUI.Label(r, text, style);
            GUI.color = Color.white;
        }

        private static void Fill(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private static void Outline(Rect r, Color c)
        {
            Fill(new Rect(r.x, r.y, r.width, 2f), c);
            Fill(new Rect(r.x, r.yMax - 2f, r.width, 2f), c);
            Fill(new Rect(r.x, r.y, 2f, r.height), c);
            Fill(new Rect(r.xMax - 2f, r.y, 2f, r.height), c);
        }
    }
}
