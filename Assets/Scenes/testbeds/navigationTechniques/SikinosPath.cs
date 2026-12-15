using UnityEngine;

namespace Sikinos
{
    [DisallowMultipleComponent]
    public sealed class SikinosPath : MonoBehaviour
    {
        [Tooltip("Ground-level points in route order. Add SikinosPathStop to the points where visitors should stop.")]
        [SerializeField] private Transform[] waypoints = new Transform[0];

        private Vector3[] points;
        private SikinosPathStop[] stops;
        private float[] distances;

        public bool IsReady => points != null;
        public Vector3 GetPoint(int index) => points[index];
        public float GetDistance(int index) => distances[index];

        private void Awake()
        {
            if (waypoints.Length < 2)
            {
                Debug.LogError("Sikinos Path needs at least two waypoints.", this);
                return;
            }

            var route = new Vector3[waypoints.Length];
            stops = new SikinosPathStop[waypoints.Length];
            distances = new float[waypoints.Length];
            for (int i = 0; i < waypoints.Length; i++)
            {
                if (waypoints[i] == null)
                {
                    Debug.LogError($"Sikinos Path waypoint {i} is empty.", this);
                    return;
                }

                route[i] = waypoints[i].position;
                stops[i] = waypoints[i].GetComponent<SikinosPathStop>();
                if (i == 0)
                    continue;

                float segmentLength = PlanarDistance(route[i - 1], route[i]);
                if (segmentLength < 0.001f)
                {
                    Debug.LogError($"Sikinos Path waypoints {i - 1} and {i} overlap in XZ.", this);
                    return;
                }

                distances[i] = distances[i - 1] + segmentLength;
            }

            if (stops[stops.Length - 1] == null)
                Debug.LogWarning("Add SikinosPathStop to the last waypoint so it can be a destination.", this);

            points = route;
        }

        public bool TryProject(Vector3 position, out Vector3 nearest, out int nextWaypoint, out float distance)
        {
            nearest = default;
            nextWaypoint = -1;
            distance = 0f;
            if (!IsReady)
                return false;

            float bestSquared = float.PositiveInfinity;
            for (int i = 1; i < points.Length; i++)
            {
                Vector3 segment = Horizontal(points[i] - points[i - 1]);
                Vector3 offset = Horizontal(position - points[i - 1]);
                float t = Mathf.Clamp01(Vector3.Dot(offset, segment) / segment.sqrMagnitude);
                float squared = (offset - segment * t).sqrMagnitude;
                if (squared >= bestSquared)
                    continue;

                bestSquared = squared;
                nearest = Vector3.Lerp(points[i - 1], points[i], t);
                nextWaypoint = i;
                distance = Mathf.Lerp(distances[i - 1], distances[i], t);
            }

            return true;
        }

        public int FindNextStop(float distance, float tolerance)
        {
            for (int i = 0; i < stops.Length; i++)
            {
                if (stops[i] != null && distances[i] > distance + tolerance)
                    return i;
            }

            return -1;
        }

        public int FindStopIndex(SikinosPathStop stop)
        {
            return stop != null ? System.Array.IndexOf(stops, stop) : -1;
        }

        public int GetStopNumber(int waypoint)
        {
            int number = 0;
            for (int i = 0; i <= waypoint; ++i)
                if (stops[i] != null)
                    ++number;
            return number;
        }

        internal static Vector3 Horizontal(Vector3 value)
        {
            value.y = 0f;
            return value;
        }

        internal static float PlanarDistance(Vector3 a, Vector3 b)
        {
            return Horizontal(a - b).magnitude;
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.cyan;
            for (int i = 1; i < waypoints.Length; i++)
            {
                if (waypoints[i - 1] != null && waypoints[i] != null)
                    Gizmos.DrawLine(waypoints[i - 1].position, waypoints[i].position);
            }
        }
    }
}
