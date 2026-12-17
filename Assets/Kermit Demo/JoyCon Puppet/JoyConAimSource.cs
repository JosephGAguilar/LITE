using System;
using UnityEngine;

namespace LITE
{
    // lets a Joy-Con drive the combat beam as an IAimSource. aim is relative: recentering sets "forward".
    // pitch comes from gravity and doesn't drift; yaw can wander slowly, so recenter between scenes.
    public class JoyConAimSource : MonoBehaviour, IAimSource
    {
        [SerializeField] private JoyConInput input;
        [Tooltip("Which Joy-Con axis points down the barrel, in the Joy-Con's own axes. Try (0,0,1), then (0,1,0), " +
                 "until the debug line points where the Joy-Con points.")]
        [SerializeField] private Vector3 pointerAxis = Vector3.forward;
        [Tooltip("Aim is relative to this object's forward (the StagePlane or the screen). Empty = world forward.")]
        [SerializeField] private Transform forwardReference;
        [SerializeField] private bool invertYaw;
        [SerializeField] private bool invertPitch;
        [Tooltip("Higher = snappier, lower = steadier. 0 = off.")]
        [SerializeField] private float smoothing = 25f;
        [SerializeField] private float triggerCooldown = 0.15f;

        public event Action Fired;
        public bool HasSignal => input != null && input.HasSignal;
        public Vector3 Direction => forwardReference != null ? forwardReference.rotation * localAim : localAim;

        private Vector3 localAim = Vector3.forward;
        private Vector3 forward0;           // horizontal reference direction in the Joy-Con's frame, set on recenter.
        private bool haveForward;
        private float lastFire = -100f;

        // subscribes to the Joy-Con's recenter and fire events.
        private void OnEnable()
        {
            if (input == null) return;
            input.Recentered += OnRecentered;
            input.Fired += OnFired;
        }

        // unsubscribes from the Joy-Con's events.
        private void OnDisable()
        {
            if (input == null) return;
            input.Recentered -= OnRecentered;
            input.Fired -= OnFired;
        }

        // asks the Joy-Con to recenter, making the current pose forward.
        public void Recenter() => input.Recenter();

        // clears the horizontal reference so the next frame takes a new one.
        private void OnRecentered() => haveForward = false;

        // forwards a fire press, ignoring presses that come too soon after the last one.
        private void OnFired()
        {
            if (Time.time - lastFire < triggerCooldown) return;
            lastFire = Time.time;
            Fired?.Invoke();
        }

        // converts the Joy-Con's orientation into a smoothed aim direction relative to the recentered forward.
        private void Update()
        {
            if (!HasSignal) return;

            Vector3 up = input.WorldUp;
            Vector3 pointing = (input.Orientation * pointerAxis.normalized).normalized;    // barrel direction in the orientation's frame.

            // split the pointing direction into elevation (angle above horizontal) and a flat heading.
            float elevation = Mathf.Asin(Mathf.Clamp(Vector3.Dot(pointing, up), -1f, 1f));
            Vector3 flat = pointing - up * Vector3.Dot(pointing, up);
            if (flat.sqrMagnitude < 1e-4f) return;                      // pointing straight up or down leaves heading undefined, so hold the last aim.
            flat.Normalize();

            if (!haveForward) { forward0 = flat; haveForward = true; }

            // compass heading relative to the recentered direction, about the up axis.
            float heading = Vector3.SignedAngle(forward0, flat, up) * Mathf.Deg2Rad;
            if (invertYaw) heading = -heading;
            if (invertPitch) elevation = -elevation;

            // rebuild a direction from heading and elevation, then ease toward it.
            Vector3 target = new Vector3(Mathf.Cos(elevation) * Mathf.Sin(heading), Mathf.Sin(elevation), Mathf.Cos(elevation) * Mathf.Cos(heading));
            localAim = smoothing > 0f ? Vector3.Slerp(localAim, target, 1f - Mathf.Exp(-smoothing * Time.deltaTime)) : target;
        }
    }
}
