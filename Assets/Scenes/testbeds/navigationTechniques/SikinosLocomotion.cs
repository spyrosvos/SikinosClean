using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace Sikinos
{
    [DisallowMultipleComponent]
    public sealed class SikinosLocomotion : LocomotionProvider
    {
        public enum NavigationMode
        {
            FreeTeleport,
            SlowSteering,
            AutomaticPath,
            StopTeleport,
            StopWalk,
            RoomScale,
            WalkingInPlace
        }

        [Header("Scene and input")]
        [SerializeField] private SikinosPath path;
        [SerializeField] private Transform head;
        [SerializeField] private Transform aimOrigin;
        [SerializeField] private InputActionReference participantTrigger;
        [SerializeField] private InputActionReference nextModeButton;
        [SerializeField] private NavigationMode initialMode = NavigationMode.FreeTeleport;
        [SerializeField] private NavigationMode[] modeOrder =
        {
            NavigationMode.FreeTeleport, NavigationMode.SlowSteering, NavigationMode.AutomaticPath,
            NavigationMode.StopTeleport, NavigationMode.StopWalk, NavigationMode.RoomScale,
            NavigationMode.WalkingInPlace
        };

        [Header("Targeting")]
        [SerializeField] private LayerMask aimLayers;
        [SerializeField] private LayerMask groundLayers;
        [SerializeField, Min(0.1f)] private float aimRange = 15f;
        [Tooltip("Straight ray length for StopTeleport and StopWalk, in metres.")]
        [SerializeField, Min(0.1f)] private float stopAimRange = 25f;
        [Tooltip("Extend the ray when skipping waypoints leaves the next active stop beyond Stop Aim Range.")]
        [SerializeField] private bool extendRangeToNextStop = true;
        [SerializeField] private bool limitFreeTeleportToPath = true;
        [SerializeField] private bool limitSteeringToPath = true;
        [SerializeField, Min(0.05f)] private float pathHalfWidth = 0.75f;
        [SerializeField] private bool onlyAllowNextStop = true;
        [Tooltip("Ignore small body shifts around a reached stop, in metres. Also defines when you are already at the start.")]
        [SerializeField, Min(0.05f)] private float stopRadius = 0.6f;
        [SerializeField, Range(0f, 85f)] private float maxSlope = 30f;

        [Header("Free teleport - XR Template projectile")]
        [SerializeField, Min(0.1f)] private float arcVelocity = 10f;
        [SerializeField, Min(0.1f)] private float arcAcceleration = 9.8f;
        [SerializeField, Min(0f)] private float additionalGroundHeight = 0.1f;
        [SerializeField, Min(0f)] private float additionalFlightTime = 0.5f;
        [SerializeField, Range(3, MaxArcSamples)] private int arcSamples = 50;
        [SerializeField, Min(0f)] private float reticleOffset = 0.02f;

        [Header("Continuous movement")]
        [SerializeField, Min(0.01f)] private float steeringSpeed = 0.7f;
        [SerializeField, Min(0.01f)] private float pathSpeed = 0.7f;
        [SerializeField, Min(0.01f)] private float acceleration = 1f;
        [SerializeField, Min(0.01f)] private float braking = 1.4f;
        [SerializeField, Min(0.05f)] private float groundProbeUp = 0.35f;
        [SerializeField, Min(0.05f)] private float groundProbeDown = 0.6f;
        [SerializeField, Min(0.05f)] private float maxPathJoinDistance = 1f;

        [Header("Walking in place - arm swing")]
        [Tooltip("Require the right trigger as well as alternating arm motion. Release to stop immediately.")]
        [SerializeField] private bool requireWalkingTrigger;
        [Tooltip("Minimum opposite travel of each hand per stroke, in metres.")]
        [SerializeField, Range(0.025f, 0.15f)] private float minimumArmSwing = 0.05f;
        [Tooltip("How many alternating strokes are needed to start. Three filters out a single reach and return.")]
        [SerializeField, Range(2, 5)] private int swingsToStart = 3;
        [Tooltip("Seconds of quiet allowed at the end of a swing before stopping.")]
        [SerializeField, Range(0.15f, 0.5f)] private float swingStopDelay = 0.26f;

        [Header("Feedback")]
        [SerializeField] private LineRenderer aimLine;
        [SerializeField] private Transform validTargetReticle;
        [SerializeField] private Color validAimColor = Color.green;
        [SerializeField] private Color invalidAimColor = Color.red;
        [SerializeField] private Color stopHighlightColor = Color.green;
        [SerializeField] private TMP_Text debugText;
        [SerializeField] private AudioSource walkingLoop;

        private const int MaxArcSamples = 100;
        private readonly Vector3[] aimPoints = new Vector3[MaxArcSamples];
        private readonly RaycastHit[] stopHits = new RaycastHit[16];
        private string aimHint;
        private int hintWaypoint = -1;
        private Transform reticle;
        private InputDevice aimingDevice;
        private bool previewValid;
        private Vector3 previewPosition;
        private int previewStop;
        private const float ArrivalTolerance = 0.015f;
        private const float MinimumMotion = 0.00005f;
        private const float BlockedTime = 0.35f;
        private readonly XROriginMovement movement = new XROriginMovement();
        private readonly XRBodyGroundPosition teleport = new XRBodyGroundPosition();
        private DelegateXRBodyTransformation stepTransformation;
        private InputAction triggerInput;
        private InputAction modeInput;
        private InputAction restartInput;
        private bool ownsTriggerInput;
        private bool ownsModeInput;
        private bool ownsRestartInput;
        private bool restartArmed;
        private bool restarting;
        private bool triggerArmed;
        private bool hasFocus = true;
        private bool applicationPaused;
        private bool stepQueued;
        private float stepTime;

        private readonly SikinosArmSwing armSwing = new SikinosArmSwing();
        private bool steer;
        private string steeringStatus;
        private bool teleportPending;
        private Vector3 teleportDestination;
        private int teleportStop = -1;
        private int lastReachedStop = -1;
        private bool routeStartPending;
        private int requestedStop;
        private bool routeMoving;
        private int destinationStop = -1;
        private int nextWaypoint;
        private Vector3 joinPoint;
        private bool joining;
        private float speed;
        private float blockedSeconds;

        public NavigationMode ActiveMode { get; private set; }

        protected override void Awake()
        {
            base.Awake();
            // Existing NavigationTest scenes have the original six entries serialized.
            // Append at runtime only for the original order, leaving custom lists intact.
            bool originalOrder = modeOrder.Length == 6;
            for (int i = 0; originalOrder && i < modeOrder.Length; ++i)
                originalOrder = modeOrder[i] == (NavigationMode)i;
            if (originalOrder)
            {
                Array.Resize(ref modeOrder, modeOrder.Length + 1);
                modeOrder[modeOrder.Length - 1] = NavigationMode.WalkingInPlace;
            }
            stepTransformation = new DelegateXRBodyTransformation(ApplyStep);
            ActiveMode = initialMode;
            if (aimLine != null)
            {
                aimLine.useWorldSpace = true;
                aimLine.positionCount = 0;
                aimLine.enabled = false;
            }

            // The Starter Assets reticle is a prefab. Never move or toggle the asset itself.
            if (validTargetReticle != null)
            {
                reticle = validTargetReticle.gameObject.scene.IsValid()
                    ? validTargetReticle
                    : Instantiate(validTargetReticle, transform, false);
                reticle.gameObject.SetActive(false);
            }

            if (walkingLoop != null)
            {
                walkingLoop.playOnAwake = false;
                walkingLoop.loop = true;
            }

            if (head == null || participantTrigger == null || mediator == null)
                Debug.LogError("Sikinos Locomotion needs Head, Participant Trigger and a Locomotion Mediator.", this);
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            triggerInput = participantTrigger != null ? participantTrigger.action : null;
            modeInput = nextModeButton != null ? nextModeButton.action : null;
            // Resolve the new binding from the existing Testbed map so previously
            // saved scenes do not need a new serialized action reference.
            restartInput = (modeInput?.actionMap ?? triggerInput?.actionMap)?.FindAction("RestartScene");
            ownsTriggerInput = EnableIfNeeded(triggerInput);
            ownsModeInput = EnableIfNeeded(modeInput);
            ownsRestartInput = EnableIfNeeded(restartInput);
            restartArmed = false;
            StopCurrentMotion();
            SetStatus();
        }

        protected override void OnDisable()
        {
            StopCurrentMotion();
            if (ownsTriggerInput)
                triggerInput.Disable();
            if (ownsModeInput)
                modeInput.Disable();
            if (ownsRestartInput)
                restartInput.Disable();
            base.OnDisable();
        }

        private static bool EnableIfNeeded(InputAction action)
        {
            if (action == null || action.enabled)
                return false;

            action.Enable();
            return true;
        }

        public void SetMode(NavigationMode mode)
        {
            StopCurrentMotion();
            ActiveMode = mode;
            SetStatus();
        }

        public void SelectNextMode()
        {
            if (modeOrder.Length == 0)
                return;

            int index = Array.IndexOf(modeOrder, ActiveMode);
            SetMode(modeOrder[(index + 1) % modeOrder.Length]);
        }

        private void RestartScene()
        {
            restartArmed = false;
            StopCurrentMotion();
            var scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path))
            {
                SetStatus("Save the scene before restarting");
                return;
            }

            SetStatus("Restarting");
#if UNITY_EDITOR
            // NavigationTest can be open in Play Mode without being in the build.
            restarting = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                scene.path, new LoadSceneParameters(LoadSceneMode.Single)) != null;
#else
            restarting = scene.buildIndex >= 0 && scene.buildIndex < SceneManager.sceneCountInBuildSettings &&
                         SceneManager.LoadSceneAsync(scene.buildIndex, LoadSceneMode.Single) != null;
#endif
            if (!restarting)
                SetStatus("Restart unavailable");
        }

        private void Update()
        {
            if (restarting)
                return;

            if (hasFocus && !applicationPaused && restartInput != null && restartInput.enabled)
            {
                // Require a release after loading, including when Y is held across scenes.
                if (restartArmed && restartInput.WasPressedThisFrame())
                {
                    RestartScene();
                    return;
                }
                if (!restartInput.IsPressed())
                    restartArmed = true;
            }

            bool walkingMode = ActiveMode == NavigationMode.WalkingInPlace;
            bool triggerAvailable = triggerInput != null && triggerInput.enabled;
            if (!hasFocus || applicationPaused || head == null || mediator == null ||
                (!triggerAvailable && (!walkingMode || requireWalkingTrigger)))
            {
                if (aimingDevice != null || steer || routeMoving || stepQueued || armSwing.Tracking)
                    StopCurrentMotion();
                return;
            }

            if (modeInput != null && modeInput.WasPressedThisFrame())
            {
                SelectNextMode();
                return;
            }

            bool held = triggerAvailable && triggerInput.IsPressed();
            bool pressed = triggerArmed && triggerAvailable && triggerInput.WasPressedThisFrame();
            if (!held)
                triggerArmed = true;

            steer = walkingMode ? UpdateArmSwing(triggerArmed && held)
                                : ActiveMode == NavigationMode.SlowSteering && triggerArmed && held;
            if (!walkingMode && !steer)
                SetSteeringStatus(null);

            bool pickingTarget = ActiveMode == NavigationMode.FreeTeleport || ActiveMode == NavigationMode.StopTeleport ||
                                 (ActiveMode == NavigationMode.StopWalk && destinationStop < 0 && !routeStartPending);
            if (pickingTarget)
                HandleAimInput(held, pressed);
            else if (pressed && (ActiveMode == NavigationMode.AutomaticPath || ActiveMode == NavigationMode.StopWalk))
                ToggleRoute();

            if (steer || routeMoving || routeStartPending || teleportPending)
                QueueStep();
            else if (!stepQueued)
            {
                speed = 0f;
                SetWalkingAudio(false);
                EndLocomotion();
            }
        }

        private bool UpdateArmSwing(bool triggerHeld)
        {
            if (requireWalkingTrigger && !triggerHeld)
            {
                armSwing.Reset();
                SetSteeringStatus("Hold trigger and swing arms");
                return false;
            }

            if (Time.deltaTime <= 0f)
                armSwing.Reset();
            else if (armSwing.Update(Time.unscaledDeltaTime, minimumArmSwing, swingsToStart, swingStopDelay))
                return true;

            SetSteeringStatus(armSwing.Tracking ? "Swing arms alternately" : "Check headset and controllers");
            return false;
        }

        private void HandleAimInput(bool held, bool pressed)
        {
            if (pressed && held)
            {
                aimingDevice = triggerInput.activeControl?.device;
                previewValid = false;
            }

            if (aimingDevice == null)
                return;

            if (!CanAim() || (held && triggerInput.activeControl?.device != aimingDevice))
            {
                HideAim();
                return;
            }

            if (held)
                return;

            // Confirm only a displayed, still valid destination. A quick tap without a
            // preview, a discarded action or a lost controller must never cause a jump.
            bool confirm = previewValid && triggerInput.WasReleasedThisFrame() &&
                           TraceAim(out _, out _, out int stop, out _) && stop == previewStop;
            HideAim();
            if (!confirm)
                return;

            if (ActiveMode == NavigationMode.StopWalk)
                RequestRoute(previewStop);
            else
            {
                teleportDestination = previewPosition;
                teleportStop = previewStop;
                teleportPending = true;
            }
        }

        private bool CanAim()
        {
            return aimOrigin != null && aimOrigin.gameObject.activeInHierarchy &&
                   aimingDevice != null && aimingDevice.added && aimingDevice.enabled &&
                   (!(aimingDevice is TrackedDevice tracked) || tracked.isTracked.isPressed);
        }

        // Draw after the body transformer so a snap turn also updates the arc this frame.
        private void LateUpdate()
        {
            if (aimingDevice == null)
                return;
            if (!CanAim() || !triggerInput.IsPressed())
            {
                HideAim();
                return;
            }

            previewValid = TraceAim(out int count, out previewPosition, out previewStop, out Vector3 normal);
            if (path != null && (ActiveMode == NavigationMode.StopTeleport || ActiveMode == NavigationMode.StopWalk))
                path.HighlightTarget(previewValid ? previewStop : -1, stopHighlightColor);
            if (aimLine != null)
            {
                aimLine.positionCount = count;
                for (int i = 0; i < count; ++i)
                    aimLine.SetPosition(i, aimPoints[i]);
                aimLine.startColor = previewValid ? validAimColor : invalidAimColor;
                aimLine.endColor = aimLine.startColor;
                aimLine.enabled = true;
            }

            if (reticle == null)
                return;

            if (previewValid)
            {
                Vector3 forward = Vector3.ProjectOnPlane(head.forward, normal);
                if (forward.sqrMagnitude < 0.0001f)
                    forward = Vector3.ProjectOnPlane(transform.forward, normal);
                reticle.SetPositionAndRotation(previewPosition + normal * reticleOffset,
                    Quaternion.LookRotation(forward, normal));
            }
            if (reticle.gameObject.activeSelf != previewValid)
                reticle.gameObject.SetActive(previewValid);
        }

        private bool TraceAim(out int count, out Vector3 target, out int stop, out Vector3 normal)
        {
            Vector3 start = aimOrigin.position;
            Vector3 forward = aimOrigin.forward;
            aimPoints[0] = start;
            target = default;
            normal = Vector3.up;
            stop = -1;
            if (ActiveMode == NavigationMode.FreeTeleport)
            {
                if (!TraceArc(start, forward, out count, out RaycastHit ground))
                    return false;

                target = ground.point;
                normal = ground.normal;
                return IsGroundLayer(ground.collider.gameObject.layer) && IsWalkableSlope(normal) &&
                       (!limitFreeTeleportToPath || IsInPath(target));
            }

            // Distant stop markers can be beyond the range of the projectile.
            count = 2;
            aimPoints[1] = start + forward * stopAimRange;
            return TraceStop(start, forward, out stop, out target);
        }

        private bool TraceArc(Vector3 origin, Vector3 forward, out int count, out RaycastHit hit)
        {
            // Same flight time and sampling as XRI Projectile Curve, with our own
            // path checks. The first solid hit terminates both the physics and the line.
            float gravity = Mathf.Max(0.1f, arcAcceleration);
            Vector3 velocity = forward * arcVelocity;
            float height = Mathf.Abs(origin.y - transform.position.y) + additionalGroundHeight;
            float duration = (velocity.y + Mathf.Sqrt(velocity.y * velocity.y + 2f * gravity * height)) /
                             gravity + additionalFlightTime;
            int samples = Mathf.Clamp(arcSamples, 3, MaxArcSamples);
            float interval = duration / (samples - 1);
            count = 1;
            hit = default;
            for (int i = 1; i < samples; ++i)
            {
                float t = i * interval;
                Vector3 offset = velocity * t + Vector3.down * (0.5f * gravity * t * t);
                bool atLimit = offset.sqrMagnitude >= aimRange * aimRange;
                Vector3 end = origin + (atLimit ? offset.normalized * aimRange : offset);
                Vector3 previous = aimPoints[count - 1];
                // Ignore the trigger spheres used to select stops in the other modes.
                if (Physics.Linecast(previous, end, out hit, aimLayers.value, QueryTriggerInteraction.Ignore))
                {
                    aimPoints[count++] = hit.point;
                    return true;
                }
                aimPoints[count++] = end;
                if (atLimit)
                    break;
            }
            return false;
        }

        private bool TraceStop(Vector3 start, Vector3 forward, out int stop, out Vector3 target)
        {
            stop = -1;
            target = default;
            if (!TryPlanRoute(head.position, out Vector3 nearest, out _, out int nextStop))
            {
                if (path != null)
                    path.HideTargets();
                SetAimHint("Route unavailable");
                return false;
            }
            if (nextStop < 0)
            {
                path.HideTargets();
                SetAimHint("End of path");
                return false;
            }
            if (ActiveMode == NavigationMode.StopWalk &&
                SikinosPath.PlanarDistance(head.position, nearest) > maxPathJoinDistance)
            {
                path.HideTargets();
                SetAimHint("Start closer to the path");
                return false;
            }

            // Show targets before raycasting so a newly revealed sphere is selectable
            // on the first frame. Keep the same filters for release confirmation.
            path.ShowTargets(nextStop, onlyAllowNextStop);
            float range = extendRangeToNextStop
                ? path.RangeToCoverStop(nextStop, start, stopAimRange)
                : stopAimRange;
            aimPoints[1] = start + forward * range;

            // Hits are unordered. Ignore inactive markers but keep world occlusion.
            RaycastHit[] hits = stopHits;
            int count = Physics.RaycastNonAlloc(start, forward, hits, range,
                aimLayers.value, QueryTriggerInteraction.Collide);
            if (count == hits.Length)
            {
                hits = Physics.RaycastAll(start, forward, range, aimLayers.value, QueryTriggerInteraction.Collide);
                count = hits.Length;
            }
            float closest = float.PositiveInfinity;
            for (int i = 0; i < count; ++i)
            {
                if (hits[i].distance >= closest)
                    continue;
                Collider collider = hits[i].collider;
                var marker = collider.GetComponentInParent<SikinosPathStop>();
                int index = path.FindStopIndex(marker);
                if (index < 0 && (collider.gameObject.layer == path.StopTargetLayer ||
                                  (marker != null && !marker.isActiveAndEnabled)))
                    continue;
                if (index >= 0 && !path.IsAllowedStop(index, nextStop, onlyAllowNextStop))
                    continue;

                closest = hits[i].distance;
                aimPoints[1] = hits[i].point;
                stop = index;
            }
            if (stop < 0)
            {
                if (onlyAllowNextStop)
                    SetAimHint("Aim at stop", nextStop);
                else
                    SetAimHint("Aim at a stop ahead");
                return false;
            }

            Vector3 point = path.GetPoint(stop);
            bool valid = TryGround(point, point.y, out target);
            SetAimHint(valid ? "Stop" : "Check ground at stop", stop);
            return valid;
        }

        private void SetAimHint(string hint, int waypoint = -1)
        {
            if (hint == aimHint && waypoint == hintWaypoint)
                return;

            aimHint = hint;
            hintWaypoint = waypoint;
            SetStatus(waypoint < 0 ? hint : $"{hint} {path.GetStopNumber(waypoint)}");
        }

        private void ToggleRoute()
        {
            if (routeMoving || routeStartPending)
            {
                routeMoving = false;
                routeStartPending = false;
                speed = 0f;
                blockedSeconds = 0f;
                SetWalkingAudio(false);
                SetStatus("Paused");
            }
            else if (destinationStop >= 0)
            {
                routeMoving = true;
                SetStatus("Moving");
            }
            else if (ActiveMode == NavigationMode.AutomaticPath)
            {
                RequestRoute(-1);
            }
        }

        private void RequestRoute(int stop)
        {
            requestedStop = stop;
            routeStartPending = true;
        }

        // Use the same notion of progress for the aiming preview and actual walking.
        private bool TryPlanRoute(Vector3 position, out Vector3 nearest, out int firstWaypoint, out int nextStop)
        {
            nearest = default;
            firstWaypoint = nextStop = -1;
            if (path == null || !path.TryProject(position, out nearest, out firstWaypoint, out float progress))
                return false;

            if (lastReachedStop >= 0 && SikinosPath.PlanarDistance(position, path.GetPoint(lastReachedStop)) <= stopRadius)
            {
                // A head shift while waiting must not send us back to the same stop.
                nearest = position;
                firstWaypoint = lastReachedStop + 1;
                progress = path.GetDistance(lastReachedStop);
            }
            else if (progress == 0f)
            {
                // Projection clamps the approach to the start. Give it negative
                // progress so the first waypoint can itself be a destination.
                float approach = SikinosPath.PlanarDistance(position, nearest);
                if (approach > stopRadius)
                {
                    firstWaypoint = 0;
                    progress = -approach;
                }
            }

            nextStop = path.FindNextStop(progress, ArrivalTolerance);
            return true;
        }

        private void BeginRoute(Vector3 feet)
        {
            routeStartPending = false;
            if (!TryPlanRoute(feet, out joinPoint, out nextWaypoint, out int nextStop))
            {
                SetStatus("Route unavailable");
                return;
            }

            float joinDistance = SikinosPath.PlanarDistance(feet, joinPoint);
            if (joinDistance > maxPathJoinDistance)
            {
                SetStatus("Start closer to the path");
                return;
            }

            destinationStop = requestedStop >= 0 ? requestedStop : nextStop;
            if (!path.IsAllowedStop(destinationStop, nextStop, onlyAllowNextStop))
            {
                destinationStop = -1;
                SetStatus(nextStop < 0 ? "End of path" : "Select stop again");
                return;
            }

            joining = nextWaypoint != 0 && joinDistance > ArrivalTolerance;
            blockedSeconds = 0f;
            routeMoving = true;
            SetStatus("Moving");
        }

        private void QueueStep()
        {
            if (stepQueued)
                return;

            if (locomotionState != LocomotionState.Moving && !TryStartLocomotionImmediately())
                return;

            stepTime = Mathf.Min(Time.deltaTime, 0.05f);
            stepQueued = TryQueueTransformation(stepTransformation);
        }

        private void ApplyStep(XRMovableBody body)
        {
            if (!stepQueued)
                return;

            stepQueued = false;
            if (!isActiveAndEnabled || !hasFocus || applicationPaused)
                return;

            if (teleportPending)
            {
                teleportPending = false;
                if (teleportStop >= 0 && !path.IsStop(teleportStop))
                {
                    SetStatus("Stop disabled");
                    return;
                }
                teleport.targetPosition = teleportDestination;
                teleport.Apply(body);
                lastReachedStop = teleportStop;
                SetStatus("Arrived");
                return;
            }

            Vector3 feet = body.GetBodyGroundWorldPosition();
            if (routeStartPending)
                BeginRoute(feet);

            if (stepTime <= 0f)
            {
                SetWalkingAudio(false);
                return;
            }

            bool moved = false;
            if (steer)
                moved = StepSteering(body, feet);
            else if (routeMoving)
                moved = StepRoute(body, feet);

            SetWalkingAudio(moved);
            if (steer)
            {
                if (!moved)
                    SetSteeringStatus("Movement blocked");
                else if (walkingLoop == null || !walkingLoop.isPlaying || walkingLoop.mute || walkingLoop.volume <= 0f)
                    SetSteeringStatus("Walking - check AudioSource");
                else
                    SetSteeringStatus("Walking");
            }
        }

        private bool StepSteering(XRMovableBody body, Vector3 feet)
        {
            Vector3 direction = SikinosPath.Horizontal(head.forward);
            if (direction.sqrMagnitude < 0.01f)
            {
                speed = 0f;
                return false;
            }

            speed = Mathf.MoveTowards(speed, steeringSpeed, acceleration * stepTime);
            Vector3 candidate = feet + direction.normalized * (speed * stepTime);
            if (limitSteeringToPath && !IsInPath(candidate))
            {
                speed = 0f;
                return false;
            }

            if (!TryMove(body, feet, candidate, out Vector3 after))
            {
                speed = 0f;
                return false;
            }

            return SikinosPath.PlanarDistance(feet, after) > MinimumMotion;
        }

        private bool StepRoute(XRMovableBody body, Vector3 feet)
        {
            // An instructor can switch off a stop during the walk. Only automatic
            // movement may continue to a different destination without a new choice.
            if (!path.IsStop(destinationStop))
            {
                destinationStop = ActiveMode == NavigationMode.AutomaticPath
                    ? path.FindNextStop(path.GetDistance(destinationStop), ArrivalTolerance)
                    : -1;
                if (destinationStop < 0)
                {
                    routeMoving = false;
                    speed = 0f;
                    blockedSeconds = 0f;
                    SetStatus(ActiveMode == NavigationMode.AutomaticPath ? "End of path" : "Stop disabled");
                    return false;
                }
            }

            Vector3 target = joining ? joinPoint : path.GetPoint(nextWaypoint);
            float distanceToTarget = SikinosPath.PlanarDistance(feet, target);
            while (distanceToTarget <= ArrivalTolerance)
            {
                ReachRoutePoint();
                if (!routeMoving)
                    return false;

                target = path.GetPoint(nextWaypoint);
                distanceToTarget = SikinosPath.PlanarDistance(feet, target);
            }

            float remaining = distanceToTarget + path.GetDistance(destinationStop) - path.GetDistance(nextWaypoint);
            if (joining)
                remaining += SikinosPath.PlanarDistance(joinPoint, path.GetPoint(nextWaypoint));

            float desiredSpeed = Mathf.Min(pathSpeed, Mathf.Sqrt(2f * braking * remaining));
            speed = Mathf.MoveTowards(speed, desiredSpeed, (speed > desiredSpeed ? braking : acceleration) * stepTime);
            if (speed * stepTime <= 0f)
                return false;

            Vector3 candidate = feet + SikinosPath.Horizontal(target - feet).normalized *
                                Mathf.Min(distanceToTarget, speed * stepTime);
            bool groundFound = TryMove(body, feet, candidate, out Vector3 after);
            float distanceAfterMove = SikinosPath.PlanarDistance(after, target);
            bool madeProgress = groundFound && distanceToTarget - distanceAfterMove > MinimumMotion;
            blockedSeconds = madeProgress ? 0f : blockedSeconds + stepTime;
            if (blockedSeconds >= BlockedTime)
            {
                routeMoving = false;
                speed = 0f;
                blockedSeconds = 0f;
                SetStatus("Path blocked. Press again to retry.");
                return false;
            }

            if (distanceAfterMove <= ArrivalTolerance)
                ReachRoutePoint();

            return routeMoving && SikinosPath.PlanarDistance(feet, after) > MinimumMotion;
        }

        private void ReachRoutePoint()
        {
            if (joining)
                joining = false;
            else if (nextWaypoint < destinationStop)
                nextWaypoint++;
            else
            {
                lastReachedStop = destinationStop;
                destinationStop = -1;
                routeMoving = false;
                speed = 0f;
                SetStatus("Arrived at stop");
            }
        }

        private bool TryMove(XRMovableBody body, Vector3 feet, Vector3 candidate, out Vector3 after)
        {
            after = feet;
            if (!TryGround(candidate, feet.y, out Vector3 ground))
                return false;

            movement.motion = ground - feet;
            movement.Apply(body);
            after = body.GetBodyGroundWorldPosition();
            return true;
        }

        private bool TryGround(Vector3 position, float referenceY, out Vector3 ground)
        {
            ground = default;
            Vector3 start = new Vector3(position.x, referenceY + groundProbeUp, position.z);
            if (!Physics.Raycast(start, Vector3.down, out RaycastHit hit,
                    groundProbeUp + groundProbeDown, groundLayers.value, QueryTriggerInteraction.Ignore) ||
                !IsWalkableSlope(hit.normal))
                return false;

            ground = hit.point;
            return true;
        }

        private bool IsGroundLayer(int layer) => (groundLayers.value & (1 << layer)) != 0;

        private bool IsWalkableSlope(Vector3 normal)
        {
            return Vector3.Dot(normal, Vector3.up) >= Mathf.Cos(maxSlope * Mathf.Deg2Rad);
        }

        private bool IsInPath(Vector3 point)
        {
            return path != null && path.TryProject(point, out Vector3 nearest, out _, out _) &&
                   SikinosPath.PlanarDistance(point, nearest) <= pathHalfWidth;
        }

        private void HideAim()
        {
            aimingDevice = null;
            previewValid = false;
            if (path != null)
                path.HideTargets();
            if (aimHint != null)
                SetAimHint(null);
            if (aimLine != null)
                aimLine.enabled = false;
            if (reticle != null)
                reticle.gameObject.SetActive(false);
        }

        private void SetWalkingAudio(bool moving)
        {
            if (walkingLoop == null)
                return;

            if (moving && walkingLoop.isActiveAndEnabled && walkingLoop.clip != null)
            {
                if (!walkingLoop.isPlaying)
                    walkingLoop.Play();
            }
            else if (walkingLoop.isPlaying)
            {
                walkingLoop.Stop();
            }
        }

        // Avoid rebuilding the headset label every frame while the trigger is held.
        private void SetSteeringStatus(string detail)
        {
            if (steeringStatus == detail)
                return;

            steeringStatus = detail;
            SetStatus(detail);
        }

        private void SetStatus(string detail = null)
        {
            if (debugText != null)
                debugText.text = detail == null ? ActiveMode.ToString() : $"{ActiveMode} — {detail}";
        }

        private void StopCurrentMotion()
        {
            armSwing.Reset();
            triggerArmed = false;
            steer = false;
            SetSteeringStatus(null);
            teleportPending = false;
            routeStartPending = false;
            routeMoving = false;
            stepQueued = false;
            destinationStop = -1;
            speed = 0f;
            blockedSeconds = 0f;
            HideAim();
            SetWalkingAudio(false);
            EndLocomotion();
        }

        private void EndLocomotion()
        {
            if (mediator != null && isLocomotionActive)
                TryEndLocomotion();
        }

        private void OnApplicationFocus(bool focused)
        {
            hasFocus = focused;
            if (!focused)
                StopCurrentMotion();
        }

        private void OnApplicationPause(bool paused)
        {
            applicationPaused = paused;
            if (paused)
                StopCurrentMotion();
        }
    }
}
