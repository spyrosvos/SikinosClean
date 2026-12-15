using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using TrackingState = UnityEngine.XR.InputTrackingState;

namespace Sikinos
{
    // Detect a rhythm in tracking space. Moving or snap-turning the XR Origin must
    // never contribute to a swing. This class does not move the camera or rig.
    internal sealed class SikinosArmSwing
    {
        private const float SampleInterval = 0.04f;
        private const float MaxFrameGap = 0.12f;
        private const float MinHandSpeed = 0.055f;
        private const float MinStrokeTime = 0.16f;
        private const float MaxStrokeTime = 1.1f;

        // A stroke requires both hands to travel in opposite directions. Count a
        // direction once, then require a reversal. Brief pauses at the ends of
        // natural swings are allowed, but a single reach cannot sustain walking.
        private struct Rhythm
        {
            private int direction;
            private int lastStroke;
            private int strokes;
            private float distance;
            private float sinceStroke;
            private float quietTime;

            public bool Sample(float left, float right, float dt, float threshold, int required, float stopDelay)
            {
                sinceStroke += dt;
                if (sinceStroke > MaxStrokeTime)
                    this = default;

                float travel = Mathf.Min(Mathf.Abs(left), Mathf.Abs(right));
                // Allow one wrist to reverse a little sooner than the other.
                // Both must contribute travel, even when their speeds differ.
                if (left * right < 0f && travel >= 0.02f * dt &&
                    Mathf.Abs(left - right) >= 2f * MinHandSpeed * dt)
                {
                    quietTime = 0f;
                    int sign = left > 0f ? 1 : -1;
                    if (direction != sign)
                    {
                        direction = sign;
                        distance = 0f;
                    }

                    distance += travel;
                    if (distance >= threshold && sign != lastStroke)
                    {
                        strokes = lastStroke == 0 || sinceStroke < MinStrokeTime ? 1 : strokes + 1;
                        lastStroke = sign;
                        sinceStroke = 0f;
                    }
                }
                else
                {
                    quietTime += dt;
                    if (quietTime >= stopDelay)
                        this = default;
                }
                return strokes >= required;
            }
        }

        private Rhythm forwardRhythm;
        private Rhythm verticalRhythm;
        private TrackedDevice leftSource;
        private TrackedDevice rightSource;
        private TrackedDevice headSource;
        private Vector3 previousLeft;
        private Vector3 previousRight;
        private Vector3 previousForward;
        private float elapsed;
        private bool walking;

        public bool Tracking { get; private set; }

        public void Reset()
        {
            forwardRhythm = verticalRhythm = default;
            leftSource = rightSource = headSource = null;
            elapsed = 0f;
            Tracking = walking = false;
        }

        private static bool Tracked(TrackedDevice device, TrackingState required)
        {
            return device != null && device.added && device.enabled && device.isTracked.isPressed &&
                   (device.trackingState.ReadValue() & (int)required) == (int)required;
        }

        public bool Update(float dt, float threshold, int required, float stopDelay)
        {
            // Quest Touch, Touch Plus and Touch Pro all inherit XRControllerWithRumble.
            // Filtering by that layout excludes hand and palm pose devices.
            var left = InputSystem.GetDevice<XRControllerWithRumble>(CommonUsages.LeftHand);
            var right = InputSystem.GetDevice<XRControllerWithRumble>(CommonUsages.RightHand);
            var hmd = InputSystem.GetDevice<XRHMD>();
            if (dt <= 0f || dt > MaxFrameGap || left == right ||
                !Tracked(left, TrackingState.Position) || !Tracked(right, TrackingState.Position) ||
                !Tracked(hmd, TrackingState.Rotation | TrackingState.Position))
            {
                Reset();
                return false;
            }

            if (left != leftSource || right != rightSource || hmd != headSource)
            {
                Reset();
                leftSource = left;
                rightSource = right;
                headSource = hmd;
            }

            elapsed += dt;
            if (Tracking && elapsed < SampleInterval)
                return walking;

            Vector3 l = left.devicePosition.ReadValue();
            Vector3 r = right.devicePosition.ReadValue();
            Vector3 forward = SikinosPath.Horizontal(hmd.deviceRotation.ReadValue() * Vector3.forward);
            if (!(l.sqrMagnitude < float.PositiveInfinity && r.sqrMagnitude < float.PositiveInfinity &&
                  forward.sqrMagnitude >= 0.01f && forward.sqrMagnitude < float.PositiveInfinity))
            {
                Reset();
                return false;
            }
            forward = forward.normalized;
            Vector3 dl = l - previousLeft;
            Vector3 dr = r - previousRight;
            // Reject discontinuities on recenter or pose recovery.
            float maxTravel = 0.05f + 4f * elapsed;
            if (Tracking && dl.sqrMagnitude <= maxTravel * maxTravel && dr.sqrMagnitude <= maxTravel * maxTravel)
            {
                float leftForward = Vector3.Dot(dl, forward);
                float rightForward = Vector3.Dot(dr, forward);
                // A rigid turn with both hands held still relative to the torso
                // can look like opposite travel along the floor. Veto that case.
                float change = Vector3.Dot(l - r, forward) -
                               Vector3.Dot(previousLeft - previousRight, previousForward);
                if (Mathf.Abs(change) < 0.25f * Mathf.Abs(leftForward - rightForward))
                    leftForward = rightForward = 0f;

                bool swinging = forwardRhythm.Sample(leftForward, rightForward, elapsed, threshold, required, stopDelay);
                bool lifting = verticalRhythm.Sample(dl.y, dr.y, elapsed, threshold, required, stopDelay);
                walking = swinging || lifting;
            }
            else
            {
                forwardRhythm = verticalRhythm = default;
                walking = false;
            }

            previousLeft = l;
            previousRight = r;
            previousForward = forward;
            elapsed = 0f;
            Tracking = true;
            return walking;
        }
    }
}
