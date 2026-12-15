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
        private StopMarker[] markers;
        private int highlighted = -1;

        // Keep the waypoint active for path following. Only control the authored
        // StopTarget children, even if the waypoint has no active stop component.
        private sealed class StopMarker
        {
            private readonly Renderer[] renderers;
            private readonly Collider[] colliders;
            private readonly MaterialPropertyBlock[] original;
            private bool visible = true;

            public StopMarker(Transform waypoint, int layer)
            {
                renderers = System.Array.FindAll(waypoint.GetComponentsInChildren<Renderer>(true),
                    item => item.gameObject.layer == layer && item.enabled);
                colliders = System.Array.FindAll(waypoint.GetComponentsInChildren<Collider>(true),
                    item => item.gameObject.layer == layer && item.enabled);
                original = new MaterialPropertyBlock[renderers.Length];
                SetVisible(false);
            }

            public void SetVisible(bool show)
            {
                if (visible == show)
                    return;
                visible = show;
                foreach (var renderer in renderers)
                    if (renderer != null)
                        renderer.enabled = show;
                foreach (var collider in colliders)
                    if (collider != null)
                        collider.enabled = show;
            }

            public float RangeToCover(Vector3 origin, float minimum)
            {
                // The visible marker can be offset from its landing waypoint.
                foreach (var collider in colliders)
                {
                    if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy)
                        continue;
                    Bounds bounds = collider.bounds;
                    minimum = Mathf.Max(minimum, (bounds.center - origin).magnitude + bounds.extents.magnitude);
                }
                return minimum;
            }

            public void SetHighlight(bool selected, Color color, MaterialPropertyBlock tint)
            {
                for (int i = 0; i < renderers.Length; ++i)
                {
                    Renderer renderer = renderers[i];
                    if (renderer == null)
                        continue;
                    if (selected)
                    {
                        // Preserve any other overrides and never modify the shared material.
                        original[i] ??= new MaterialPropertyBlock();
                        renderer.GetPropertyBlock(original[i]);
                        renderer.GetPropertyBlock(tint);
                        tint.SetColor("_BaseColor", color);
                        tint.SetColor("_Color", color);
                        renderer.SetPropertyBlock(tint);
                    }
                    else
                        renderer.SetPropertyBlock(original[i].isEmpty ? null : original[i]);
                }
            }
        }

        private MaterialPropertyBlock highlightBlock;
        public int StopTargetLayer { get; private set; }

        public bool IsReady => points != null;
        public Vector3 GetPoint(int index) => points[index];
        public float GetDistance(int index) => distances[index];

        private void Awake()
        {
            StopTargetLayer = LayerMask.NameToLayer("StopTarget");
            markers = new StopMarker[waypoints.Length];
            for (int i = 0; i < waypoints.Length; ++i)
                if (waypoints[i] != null)
                    markers[i] = new StopMarker(waypoints[i], StopTargetLayer);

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

        public bool IsStop(int index)
        {
            return IsReady && index >= 0 && index < stops.Length &&
                   stops[index] != null && stops[index].isActiveAndEnabled;
        }

        public int FindNextStop(float distance, float tolerance)
        {
            for (int i = 0; i < stops.Length; i++)
            {
                if (IsStop(i) && distances[i] > distance + tolerance)
                    return i;
            }

            return -1;
        }

        public int FindStopIndex(SikinosPathStop stop)
        {
            return IsReady && stop != null && stop.isActiveAndEnabled ? System.Array.IndexOf(stops, stop) : -1;
        }

        public int GetStopNumber(int waypoint)
        {
            int number = 0;
            for (int i = 0; i <= waypoint; ++i)
                if (IsStop(i))
                    ++number;
            return number;
        }

        public bool IsAllowedStop(int index, int nextStop, bool onlyNext)
        {
            return nextStop >= 0 && (onlyNext ? index == nextStop : index >= nextStop) && IsStop(index);
        }

        public float RangeToCoverStop(int index, Vector3 origin, float minimum)
        {
            return markers[index].RangeToCover(origin, minimum);
        }

        public void ShowTargets(int nextStop, bool onlyNext)
        {
            if (!IsReady)
                return;
            for (int i = 0; i < markers.Length; ++i)
                markers[i].SetVisible(IsAllowedStop(i, nextStop, onlyNext));
        }

        public void HighlightTarget(int index, Color color)
        {
            if (highlighted == index)
                return;
            if (highlighted >= 0)
                markers[highlighted].SetHighlight(false, default, null);
            highlighted = IsStop(index) ? index : -1;
            if (highlighted >= 0)
            {
                highlightBlock ??= new MaterialPropertyBlock();
                markers[highlighted].SetHighlight(true, color, highlightBlock);
            }
        }

        public void HideTargets()
        {
            HighlightTarget(-1, default);
            ShowTargets(-1, true);
        }

        private void OnDisable() => HideTargets();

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
