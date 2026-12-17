using System.Reflection;
using UnityEngine;

namespace GP90
{
    /// <summary>
    /// Car handling settings, edited live in the tuning panel (Q) and saved between sessions.
    /// </summary>
    public class GP90Tuning
    {
        public const int DriftBrake = 0;      // setup A: one brake button; how hard you brake sets the drift angle
        public const int BrakeAndHandbrake = 1; // setup B: a real brake (locks up if pressed too hard) and a handbrake for drifts

        public int BrakeMode = BrakeAndHandbrake;

        // engine
        public float Power = 1f;            // multiplier on the original gear-by-gear engine force
        public float TopSpeed = 470f;       // km/h

        // steering (grip)
        public float Steer = 120f;          // turning force at low speed (original 75)
        public float HighSpeedSteer = 1.6f; // turning force multiplier at top speed (original 1)
        public float Grip = 3f;             // how quickly sideways sliding is turned into forward motion (original 0)

        // drifting
        public float DriftMinSpeed = 150f;  // km/h needed to start a drift
        public float DriftTurn = 240f;      // turning force while drifting
        public float DriftAngle = 1f;       // multiplier on the car body's drift angle
        public float DriftGrip = 0.6f;      // sideways grip while drifting (original 0)
        public float MinDriftAngle = 0.35f; // setup A: drift angle with a light brake, as a share of the full angle

        // brakes
        public float BrakeForce = 110f;     // original 50
        public float BrakeRamp = 0.5f;      // seconds for a held brake key to reach full pressure
        public float LockPoint = 0.85f;     // setup B: brake pressure where the wheels lock
        public float LockSteer = 0.15f;     // setup B: share of steering left with locked wheels

        public static readonly GP90Tuning Original = new GP90Tuning
        {
            BrakeMode = DriftBrake, Power = 1f, TopSpeed = 470f, Steer = 75f, HighSpeedSteer = 1f, Grip = 0f,
            DriftMinSpeed = 150f, DriftTurn = 240f, DriftAngle = 1f, DriftGrip = 0f, MinDriftAngle = 1f,
            BrakeForce = 50f, BrakeRamp = 0.05f, LockPoint = 1f, LockSteer = 1f,
        };

        private static GP90Tuning _current;
        public static GP90Tuning Current
        {
            get
            {
                if (_current == null) _current = Load();
                return _current;
            }
        }

        public class Setting
        {
            public string Field, Label, Hint, Format;
            public float Min, Max, Step;
            public int OnlyMode = -1; // -1 = both setups
            public float Get(GP90Tuning t) { return (float)typeof(GP90Tuning).GetField(Field).GetValue(t); }
            public void Set(GP90Tuning t, float v) { typeof(GP90Tuning).GetField(Field).SetValue(t, Mathf.Clamp(v, Min, Max)); }
        }

        public static readonly Setting[] Settings =
        {
            new Setting { Field = "Power", Label = "Engine power", Min = 0.5f, Max = 2f, Step = 0.05f, Format = "0.00x", Hint = "Multiplier on the engine force." },
            new Setting { Field = "TopSpeed", Label = "Top speed", Min = 200f, Max = 600f, Step = 10f, Format = "0' km/h'", Hint = "Engine stops pushing above this speed." },
            new Setting { Field = "Steer", Label = "Steering", Min = 30f, Max = 300f, Step = 5f, Format = "0", Hint = "Turning force without drifting. Original: 75." },
            new Setting { Field = "HighSpeedSteer", Label = "Steering at speed", Min = 0.5f, Max = 3f, Step = 0.1f, Format = "0.0x", Hint = "Extra turning force at top speed. Original: 1.0x." },
            new Setting { Field = "Grip", Label = "Grip", Min = 0f, Max = 10f, Step = 0.25f, Format = "0.00", Hint = "Higher = the car follows its nose instead of sliding wide. Original: 0." },
            new Setting { Field = "DriftMinSpeed", Label = "Drift from", Min = 50f, Max = 300f, Step = 10f, Format = "0' km/h'", Hint = "Minimum speed to start a drift." },
            new Setting { Field = "DriftTurn", Label = "Drift turning", Min = 100f, Max = 400f, Step = 10f, Format = "0", Hint = "Turning force while drifting. Original: 240." },
            new Setting { Field = "DriftAngle", Label = "Drift angle", Min = 0.3f, Max = 1.6f, Step = 0.05f, Format = "0.00x", Hint = "How far the car body swings out in a drift." },
            new Setting { Field = "DriftGrip", Label = "Drift grip", Min = 0f, Max = 5f, Step = 0.1f, Format = "0.0", Hint = "Sideways grip while drifting. Original: 0." },
            new Setting { Field = "MinDriftAngle", Label = "Light-brake angle", Min = 0f, Max = 1f, Step = 0.05f, Format = "0%", OnlyMode = DriftBrake, Hint = "Drift angle with a light brake (full brake = 100%)." },
            new Setting { Field = "BrakeForce", Label = "Brake force", Min = 20f, Max = 400f, Step = 10f, Format = "0", Hint = "Stopping power. Original: 50." },
            new Setting { Field = "BrakeRamp", Label = "Brake build-up", Min = 0.05f, Max = 1.5f, Step = 0.05f, Format = "0.00' s'", Hint = "Time for a held brake key to reach full pressure (a trigger is read directly)." },
            new Setting { Field = "LockPoint", Label = "Lock-up point", Min = 0.5f, Max = 1f, Step = 0.05f, Format = "0%", OnlyMode = BrakeAndHandbrake, Hint = "Brake pressure where the wheels lock and steering is lost." },
            new Setting { Field = "LockSteer", Label = "Steering when locked", Min = 0f, Max = 1f, Step = 0.05f, Format = "0%", OnlyMode = BrakeAndHandbrake, Hint = "How much steering is left with locked wheels." },
        };

        public void CopyFrom(GP90Tuning other)
        {
            foreach (FieldInfo f in typeof(GP90Tuning).GetFields(BindingFlags.Public | BindingFlags.Instance)) f.SetValue(this, f.GetValue(other));
        }

        public void Save()
        {
            PlayerPrefs.SetInt("GP90.tune.BrakeMode", BrakeMode);
            foreach (Setting s in Settings) PlayerPrefs.SetFloat("GP90.tune." + s.Field, s.Get(this));
            PlayerPrefs.Save();
        }

        private static GP90Tuning Load()
        {
            var t = new GP90Tuning();
            t.BrakeMode = PlayerPrefs.GetInt("GP90.tune.BrakeMode", t.BrakeMode) == DriftBrake ? DriftBrake : BrakeAndHandbrake;
            foreach (Setting s in Settings) s.Set(t, PlayerPrefs.GetFloat("GP90.tune." + s.Field, s.Get(t)));
            return t;
        }
    }
}
