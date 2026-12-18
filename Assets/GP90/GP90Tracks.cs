using UnityEngine;

namespace GP90
{
    /// <summary>One selectable track.</summary>
    public class TrackDef
    {
        public readonly string DisplayName;
        public readonly string SceneName;   // scene that holds the race logic
        public readonly string Prefab;      // null = the track built into the scene; otherwise a prefab under a Resources folder
        public readonly float Scale;        // size multiplier for an added track (the car is tuned for wide roads)
        public readonly int RaceLaps;       // laps in Race mode

        public TrackDef(string displayName, string sceneName, string prefab = null, float scale = 1f, int raceLaps = 6)
        {
            DisplayName = displayName;
            SceneName = sceneName;
            Prefab = prefab;
            Scale = scale;
            RaceLaps = raceLaps;
        }
    }

    /// <summary>One selectable player car.</summary>
    public class CarDef
    {
        public readonly string DisplayName;
        public readonly string Prefab;      // null = the original car; otherwise a body prefab under a Resources folder

        public CarDef(string displayName, string prefab = null)
        {
            DisplayName = displayName;
            Prefab = prefab;
        }
    }

    public static class GP90Tracks
    {
        // TO ADD A TRACK FROM A 3D MODEL:
        //   1. Put the model under Assets/GP90/Models/<Name>/ and add it to GP90ContentBuilder (Assets/GP90/Editor),
        //      then run the menu GP90 > Rebuild Added Tracks And Car. That creates Resources/GP90Tracks/<Name>.prefab.
        //   2. Add a line below. The race logic of Bonus_9OsGP is reused; the racing line is traced from the road
        //      collider when the track loads. Every track is offered in Normal and Reverse.
        public static readonly TrackDef[] All =
        {
            new TrackDef("Island Circuit", "Bonus_9OsGP"),
            new TrackDef("Suzuka", "Bonus_9OsGP", "GP90Tracks/Suzuka", 1.5f, 3),
            new TrackDef("COTA", "Bonus_9OsGP", "GP90Tracks/COTA", 1.5f, 3),
            new TrackDef("Daytona", "Bonus_9OsGP", "GP90Tracks/Daytona", 1f, 3),   // road is already ~24 m wide
        };

        public static readonly CarDef[] Cars =
        {
            new CarDef("90s GP"),
            new CarDef("Ferrari F40", "GP90Cars/F40"),
        };
    }
}
