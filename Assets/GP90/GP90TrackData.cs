using UnityEngine;

namespace GP90
{
    /// <summary>Stored on an added track's prefab root by the content builder.</summary>
    public class GP90TrackData : MonoBehaviour
    {
        public MeshCollider road;
        public Vector3 spawnPosition;   // a point on the main straight, in the prefab's own space
        public Vector3 spawnForward;    // driving direction there
        public Vector3[] aiLine;        // optional hand-drawn racing line ("AI track" curve), in the prefab's own space
    }
}
