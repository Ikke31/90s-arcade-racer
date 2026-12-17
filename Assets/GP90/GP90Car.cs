using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using Rewired;
using UnityEngine;

namespace GP90
{
    /// <summary>
    /// Replaces the original car's driving state machines (accelerate brake, steer, drift, drift enter exit)
    /// with code that reads <see cref="GP90Tuning"/>. Everything else on the car (gears, sounds, brake lights,
    /// smoke, skid sounds, wheel steering, camera, lap logic) keeps running: this class writes the same
    /// variables and sends the same events the replaced state machines did.
    /// </summary>
    public class GP90Car : MonoBehaviour
    {
        private static readonly string[] Replaced = { "accelerate brake", "steer", "drift", "drift enter exit" };

        public static GP90Car Player { get; private set; }

        // live values, shown in the tuning panel
        public float BrakePressure { get; private set; }
        public bool Locked { get; private set; }
        public bool Drifting { get { return _driftDir != 0; } }
        public float Kmph { get { return _kmph != null ? _kmph.Value : 0f; } }

        private bool _ready;
        private Rigidbody _rb;
        private PlayMakerFSM _driftFsm;
        private FsmFloat _inAccel, _inBrake, _inSteer, _accelValue, _velocity, _bodyAngle, _kmph;
        private FsmBool _inDrift, _drifting, _brakesOn;
        private readonly Dictionary<string, List<FsmEventTarget>> _events = new Dictionary<string, List<FsmEventTarget>>();

        private int _driftDir;          // -1 left, 1 right, 0 not drifting
        private float _driftFactor = 1f; // setup A: share of the full drift angle, from brake pressure
        private bool _handbrakeOnly;     // setup B: handbrake held without a drift
        private bool _braking;
        private float _steer, _accel, _brakeRaw;

        public static void Attach(GameObject car)
        {
            var c = car.GetComponent<GP90Car>();
            if (c == null) c = car.AddComponent<GP90Car>();
            Player = c;
        }

        // The state machines start in the same frame as this object, so take over on the first Update,
        // when they have all run Start and loaded their actions.
        private void Update()
        {
            if (!_ready && !TakeOver()) return;
            ReadInput();
            UpdateDrift();
            WriteBackForOtherStateMachines();
            GP90Smoke.Tick();
        }

        private bool TakeOver()
        {
            _rb = GetComponent<Rigidbody>();
            PlayMakerFSM input = Fsm("INPUT"), accel = Fsm("accelerate brake"), steer = Fsm("steer"), body = Fsm("car body drift angle");
            _driftFsm = Fsm("drift");
            if (_rb == null || input == null || accel == null || steer == null || body == null || _driftFsm == null)
            {
                Debug.LogError("[GP90] Car state machines not found; keeping the original driving.");
                enabled = false;
                return false;
            }

            _inAccel = input.FsmVariables.GetFsmFloat("accelerate");
            _inBrake = input.FsmVariables.GetFsmFloat("brake");
            _inSteer = input.FsmVariables.GetFsmFloat("steer raw");
            _inDrift = input.FsmVariables.GetFsmBool("drift");
            _accelValue = accel.FsmVariables.GetFsmFloat("acceleration_value");
            _velocity = accel.FsmVariables.GetFsmFloat("velocity");
            _drifting = accel.FsmVariables.GetFsmBool("drifting");
            _brakesOn = accel.FsmVariables.GetFsmBool("brakes_on");
            _bodyAngle = body.FsmVariables.GetFsmFloat("drift_angle");
            _kmph = FsmVariables.GlobalVariables.FindFsmFloat("90s_kmph_speed");

            // remember who the drift state machine notified (smoke, skid sound, wheels), to send the same events
            foreach (FsmState state in _driftFsm.FsmStates)
                foreach (FsmStateAction action in state.Actions)
                {
                    var send = action as SendEvent;
                    if (send == null || send.sendEvent == null) continue;
                    List<FsmEventTarget> list;
                    if (!_events.TryGetValue(send.sendEvent.Name, out list)) _events[send.sendEvent.Name] = list = new List<FsmEventTarget>();
                    if (!list.Contains(send.eventTarget)) list.Add(send.eventTarget);
                }

            foreach (PlayMakerFSM f in GetComponents<PlayMakerFSM>())
                if (System.Array.IndexOf(Replaced, f.FsmName) >= 0) f.enabled = false;

            _ready = true;
            EndDrift();
            GP90Smoke.FixAll();
            return true;
        }

        private PlayMakerFSM Fsm(string fsmName)
        {
            foreach (PlayMakerFSM f in GetComponents<PlayMakerFSM>()) if (f.FsmName == fsmName) return f;
            return null;
        }

        private void Send(string eventName)
        {
            List<FsmEventTarget> list;
            if (!_events.TryGetValue(eventName, out list)) return;
            foreach (FsmEventTarget target in list) _driftFsm.Fsm.Event(target, eventName);
        }

        // ------------------------------------------------------------------ input and drift state

        private static bool HandbrakeHeld()
        {
            if (Input.GetKey(KeyCode.W)) return true;
            if (!ReInput.isReady) return false;
            foreach (Joystick j in ReInput.controllers.Joysticks)
                if (j.buttonCount > 1 && j.GetButton(1)) return true; // B / circle
            return false;
        }

        private void ReadInput()
        {
            GP90Tuning t = GP90Tuning.Current;
            _accel = _inAccel.Value;
            _steer = Mathf.Clamp(_inSteer.Value, -1f, 1f);
            _brakeRaw = Mathf.Clamp01(_inBrake.Value);

            // a trigger gives the pressure directly; a key builds it up while held
            bool analog = _brakeRaw > 0.02f && _brakeRaw < 0.98f;
            if (analog) BrakePressure = _brakeRaw;
            else if (_brakeRaw > BrakePressure) BrakePressure = Mathf.MoveTowards(BrakePressure, _brakeRaw, Time.deltaTime / Mathf.Max(0.01f, t.BrakeRamp));
            else BrakePressure = Mathf.MoveTowards(BrakePressure, _brakeRaw, Time.deltaTime / 0.08f);
        }

        private void UpdateDrift()
        {
            GP90Tuning t = GP90Tuning.Current;
            bool setupB = t.BrakeMode == GP90Tuning.BrakeAndHandbrake;
            bool driftButton = setupB ? HandbrakeHeld() : (_inDrift.Value || _brakeRaw > 0.1f);
            float kmph = Kmph;

            if (_driftDir == 0)
            {
                if (driftButton && kmph > t.DriftMinSpeed && Mathf.Abs(_steer) > 0.8f) StartDrift(_steer < 0f ? -1 : 1);
            }
            else if (!driftButton || kmph <= 50f)
            {
                EndDrift();
            }

            _driftFactor = setupB ? 1f : Mathf.Lerp(t.MinDriftAngle, 1f, BrakePressure);
            _handbrakeOnly = setupB && _driftDir == 0 && driftButton;
            _braking = _driftDir == 0 && _brakeRaw > 0.1f && (setupB || !_handbrakeOnly);
            Locked = setupB && _braking && BrakePressure >= t.LockPoint && kmph > 20f;
        }

        private void StartDrift(int dir)
        {
            _driftDir = dir;
            Send(dir < 0 ? "drift left" : "drift right");
        }

        private void EndDrift()
        {
            _driftDir = 0;
            Send("idle");
        }

        private void WriteBackForOtherStateMachines()
        {
            GP90Tuning t = GP90Tuning.Current;
            float angle = 0f;
            if (_driftDir < 0) angle = Remap(_steer - _accel, -2f, 1f, -60f, -25f);
            else if (_driftDir > 0) angle = Remap(_steer + _accel, -1f, 2f, 25f, 60f);
            _bodyAngle.Value = angle * t.DriftAngle * _driftFactor;
            _drifting.Value = _driftDir != 0;
            _brakesOn.Value = _braking || _handbrakeOnly;
            _velocity.Value = transform.InverseTransformDirection(_rb.linearVelocity).z;
        }

        // ------------------------------------------------------------------ forces

        private void FixedUpdate()
        {
            if (!_ready) return;
            GP90Tuning t = GP90Tuning.Current;
            Vector3 local = transform.InverseTransformDirection(_rb.linearVelocity);
            float vz = local.z;
            float kmph = Kmph;
            _velocity.Value = vz;

            // engine and brakes (forces along the car, like the original)
            float push = 0f;
            float engine = _accelValue.Value * t.Power;
            if (_driftDir != 0)
            {
                if (kmph < t.TopSpeed) push = _accel * engine;
            }
            else if (_braking)
            {
                if (vz > 0.5f) push = -BrakePressure * t.BrakeForce * (Locked ? 0.85f : 1f);
                else if (kmph > -80f) push = -_brakeRaw * 50f; // reverse gear, as the original
            }
            else if (_handbrakeOnly)
            {
                if (vz > 0.5f) push = -0.5f * t.BrakeForce;
            }
            else if (kmph < t.TopSpeed)
            {
                push = _accel * engine;
            }
            _rb.AddRelativeForce(0f, 0f, push, ForceMode.Force);

            // steering
            float torque = 0f;
            if (Mathf.Abs(vz) >= 2f)
            {
                if (vz < 0f)
                {
                    torque = _steer * t.Steer * -1.5f;
                }
                else if (_driftDir != 0)
                {
                    float s = _steer * t.DriftTurn;
                    if (_driftDir < 0) s = Mathf.Clamp(s, -t.DriftTurn, Remap(Mathf.Clamp01(_steer), 0f, 1f, -40f, -20f));
                    else s = Mathf.Clamp(s, Remap(Mathf.Clamp(_steer, -1f, 0f), -1f, 0f, 20f, 40f), t.DriftTurn);
                    torque = s * Mathf.Lerp(0.6f, 1f, _driftFactor);
                }
                else
                {
                    float atSpeed = Mathf.Lerp(1f, t.HighSpeedSteer, Mathf.Clamp01(kmph / Mathf.Max(1f, t.TopSpeed)));
                    torque = _steer * t.Steer * atSpeed * (Locked ? t.LockSteer : 1f);
                }
            }
            _rb.AddRelativeTorque(0f, torque, 0f, ForceMode.Force);

            // grip: turn sideways sliding into motion along the nose, keeping the speed
            float grip = _driftDir != 0 ? t.DriftGrip : t.Grip;
            if (Locked) grip *= 0.3f;
            if (_handbrakeOnly) grip *= 0.5f;
            if (grip > 0f && Mathf.Abs(vz) > 1f)
            {
                float planar = Mathf.Sqrt(local.x * local.x + vz * vz);
                float x = local.x * Mathf.Exp(-grip * Time.fixedDeltaTime);
                float z = Mathf.Sign(vz) * Mathf.Sqrt(Mathf.Max(0f, planar * planar - x * x));
                _rb.AddForce(transform.TransformDirection(new Vector3(x - local.x, 0f, z - vz)), ForceMode.VelocityChange);
            }
        }

        private static float Remap(float v, float a0, float a1, float b0, float b1)
        {
            return b0 + (v - a0) * (b1 - b0) / (a1 - a0);
        }
    }

    /// <summary>
    /// The drift smoke and dirt particles use a smoke shader whose textures did not survive the extraction,
    /// so they draw as flat grey squares. They get a copy of the tyre-smoke material instead (same 8x8
    /// animated smoke sheet). Also applied to particles that appear later (AI cars).
    /// </summary>
    public static class GP90Smoke
    {
        private static Material _smoke, _dirt;
        private static float _nextScan;

        public static void Tick()
        {
            if (Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + 2f;
            FixAll();
        }

        public static void FixAll()
        {
            if (_smoke == null && !MakeMaterials()) return;
            foreach (ParticleSystemRenderer r in Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Material[] mats = r.sharedMaterials;
                if (mats.Length == 0 || mats[0] == null || mats[0].shader == null || !mats[0].shader.name.Contains("NatureManufacture")) continue;
                mats[0] = mats[0].name.ToLowerInvariant().Contains("dirt") ? _dirt : _smoke;
                r.sharedMaterials = mats;
            }
        }

        private static bool MakeMaterials()
        {
            Material template = null;
            foreach (ParticleSystemRenderer r in Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("Tyre_Smoke") && !r.sharedMaterial.name.Contains("dirt")) { template = r.sharedMaterial; break; }
            if (template == null) return false;
            _smoke = new Material(template) { name = "GP90 Drift Smoke" };
            _smoke.SetColor("_BaseColor", new Color(0.9f, 0.9f, 0.9f, 0.75f));
            _dirt = new Material(template) { name = "GP90 Dirt" };
            _dirt.SetColor("_BaseColor", new Color(0.55f, 0.46f, 0.36f, 0.85f));
            return true;
        }
    }

    /// <summary>
    /// Puts the tyres of a swapped-in car body on pivots: the front ones copy the original car's wheel
    /// steering, and all four spin with the car's speed.
    /// </summary>
    public class GP90WheelRig : MonoBehaviour
    {
        private class Wheel
        {
            public Transform Steer, Spin;
            public bool Front;
            public float Radius;
        }

        private readonly List<Wheel> _wheels = new List<Wheel>();
        private Transform _sourcePivot; // the original front-left steering pivot
        private FsmFloat _kmph;

        public static void Rig(GameObject body, Transform pivot, Transform car)
        {
            var tires = new List<Transform>();
            foreach (Transform t in body.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("Tire") && (t.parent == null || !t.parent.name.StartsWith("Tire"))) tires.Add(t);
            if (tires.Count == 0) return;

            var rig = body.AddComponent<GP90WheelRig>();
            foreach (Transform c in car.GetComponentsInChildren<Transform>(true)) if (c.name == "wheel_FL_pivot") rig._sourcePivot = c;
            rig._kmph = FsmVariables.GlobalVariables.FindFsmFloat("90s_kmph_speed");

            float sumZ = 0f;
            var centres = new List<Bounds>();
            foreach (Transform tire in tires)
            {
                Bounds b = TireBounds(pivot, tire);
                centres.Add(b);
                sumZ += b.center.z;
            }
            float midZ = sumZ / tires.Count;

            for (int i = 0; i < tires.Count; i++)
            {
                Transform tire = tires[i];
                Bounds b = centres[i];
                var steer = new GameObject("GP90_wheel_" + tire.name).transform;
                steer.SetParent(pivot, false);
                steer.localPosition = b.center;
                steer.localRotation = Quaternion.identity;
                var spin = new GameObject("spin").transform;
                spin.SetParent(steer, false);

                var brakes = new List<Transform>();
                foreach (Transform child in tire) if (child.name.StartsWith("Brake")) brakes.Add(child);
                tire.SetParent(spin, true);
                foreach (Transform brake in brakes) brake.SetParent(steer, true); // calipers steer but do not spin

                rig._wheels.Add(new Wheel { Steer = steer, Spin = spin, Front = b.center.z > midZ, Radius = Mathf.Max(0.1f, Mathf.Max(b.extents.y, b.extents.z)) });
            }
        }

        private static Bounds TireBounds(Transform space, Transform tire)
        {
            bool any = false;
            var b = new Bounds();
            foreach (MeshFilter mf in tire.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                bool isBrake = false;
                for (Transform p = mf.transform; p != null && p != tire; p = p.parent) if (p.name.StartsWith("Brake")) isBrake = true;
                if (isBrake) continue;
                Matrix4x4 m = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                Bounds mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            return b;
        }

        private void LateUpdate()
        {
            float steerAngle = _sourcePivot != null ? Mathf.DeltaAngle(0f, _sourcePivot.localEulerAngles.y) : 0f;
            float speed = (_kmph != null ? _kmph.Value : 0f) / 3.6f;
            foreach (Wheel w in _wheels)
            {
                if (w.Front) w.Steer.localRotation = Quaternion.Euler(0f, steerAngle, 0f);
                w.Spin.localRotation *= Quaternion.Euler(speed / w.Radius * Mathf.Rad2Deg * Time.deltaTime, 0f, 0f);
            }
        }
    }
}
