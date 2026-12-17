using System;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LITE
{
    // puppets kermit with a phone running ZIG SIM: tilting turns him, moving up and down bounces him,
    // and touching the screen opens his mouth. reads from a ZigSimReceiver. not yet tested on a real phone,
    // so the rotation direction and vertical sign each have an invert toggle.
    public class PhonePuppetInput : MonoBehaviour, IPuppetInput
    {
        // how a finger press is detected from ZIG SIM's touch messages.
        public enum TouchMode
        {
            [Tooltip("Finger down = touch messages are arriving. Finger up = they stop.")]
            StreamPresence,
            [Tooltip("Finger down = the touch radius is above Min Radius. Use this if ZIG SIM keeps sending after you lift.")]
            RadiusAboveZero
        }

        [Header("Phone")]
        [SerializeField] private ZigSimReceiver receiver;
        [Tooltip("The phone's ZIG SIM device name. Blank = the first phone heard.")]
        [SerializeField] private string deviceId = "";
        [Tooltip("The phone counts as gone after this long with no data.")]
        [SerializeField] private float staleAfterSeconds = 0.3f;

        [Header("Orientation and bounce (README calibration)")]
        [Tooltip("Tick if Kermit turns the opposite way from the phone on every axis at once (the quaternion is the inverse rotation).")]
        [SerializeField] private bool invertRotation;
        [Tooltip("Tick if Kermit moves OPPOSITE to the phone (down when you lift). Same effect as Invert Bounce on the driver.")]
        [SerializeField] private bool invertVertical;

        [Header("Mouth (touch)")]
        [SerializeField] private TouchMode touchMode = TouchMode.StreamPresence;
        [Tooltip("How long after the last touch message before the finger counts as lifted. ZIG SIM sends touches at about 20 Hz.")]
        [SerializeField] private float holdTimeout = 0.12f;
        [Tooltip("A quick tap still opens the mouth for at least this long, so it is visible.")]
        [SerializeField] private float minOpenSeconds = 0.10f;
        [SerializeField] private float minRadius = 1f;

        [Header("Testing")]
        [Tooltip("Keyboard stand-ins for the editor: hold M for the mouth, R recenters.")]
        [SerializeField] private bool keyboardFallback = true;
        [Tooltip("Small read-out in the Game view (Display 1 only). Turn off for the show.")]
        [SerializeField] private bool debugOverlay = true;

        public bool HasSignal { get; private set; }
        public Quaternion Orientation { get; private set; } = Quaternion.identity;
        public bool GravityKnown { get; private set; }
        public float VerticalAccelG { get; private set; }
        public float VerticalAccelDeviceHighPassG => VerticalAccelG;       // already independent of orientation.
        public bool MouthHeld { get; private set; }
        public string ActiveDeviceId => activeId;

        public event Action Recentered;

        // marks the current pose as neutral.
        public void Recenter() => Recentered?.Invoke();

        // does nothing, since ZIG SIM gives no way to vibrate the phone.
        public void Pulse(float seconds, float strength) { }

        // phone ids already taken by a puppet, so two puppets never share one phone.
        private static readonly HashSet<string> Claimed = new HashSet<string>();

        // clears the claimed phones when play mode starts, in case domain reload is off.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Claimed.Clear();

        private string activeId;
        private bool wasTouching;
        private float openUntil = -1f;
        private ZigSimSnapshot last;
        private bool haveLast;
        private bool touching;

        // releases this puppet's phone so another can claim it.
        private void OnDisable()
        {
            if (activeId != null) Claimed.Remove(activeId);
            activeId = null;
        }

        // reads the latest phone snapshot and updates orientation, vertical acceleration and the mouth.
        private void Update()
        {
            if (receiver == null) { HasSignal = false; return; }
            ResolveDevice();

            bool kbMouth = false;
            if (keyboardFallback) ReadKeyboard(out kbMouth);

            haveLast = activeId != null && receiver.TryGetSnapshot(activeId, out last);
            if (!haveLast)
            {
                HasSignal = false;
                MouthHeld = kbMouth;
                return;
            }

            HasSignal = last.HasQuaternion && last.SecondsSinceMessage < staleAfterSeconds;

            // orientation.
            if (HasSignal) Orientation = ToUnity(last.Quaternion, invertRotation);

            // vertical acceleration: the phone's user acceleration projected onto up, where up is minus gravity.
            GravityKnown = last.HasGravity && last.HasAccel && last.Gravity.sqrMagnitude > 0.01f;
            VerticalAccelG = 0f;
            if (GravityKnown && HasSignal)
            {
                Vector3 up = -last.Gravity.normalized;
                VerticalAccelG = Vector3.Dot(last.Accel, up) * (invertVertical ? -1f : 1f);
            }

            // mouth: open while touching, and for at least minOpenSeconds after a new touch so quick taps show.
            bool recent = last.SecondsSinceTouch < holdTimeout;
            touching = recent && (touchMode == TouchMode.StreamPresence || last.TouchRadius > minRadius);
            if (touching && !wasTouching) openUntil = Time.unscaledTime + minOpenSeconds;
            wasTouching = touching;
            MouthHeld = touching || Time.unscaledTime < openUntil || kbMouth;
        }

        // converts a ZIG SIM quaternion (z-up, right-handed) into unity's y-up frame. swapping y and z is a mirror,
        // so (x,y,z,w) becomes (-x,-z,-y,w). this is mirrored in tools/puppet_math_check.py.
        public static Quaternion ToUnity(Vector4 q, bool inverse)
        {
            if (inverse) { q.x = -q.x; q.y = -q.y; q.z = -q.z; }
            var r = new Quaternion(-q.x, -q.z, -q.y, q.w);
            float m = Mathf.Sqrt(r.x * r.x + r.y * r.y + r.z * r.z + r.w * r.w);
            return m < 1e-6f ? Quaternion.identity : new Quaternion(r.x / m, r.y / m, r.z / m, r.w / m);
        }

        // claims the configured phone, or the first unclaimed phone heard if none is configured.
        private void ResolveDevice()
        {
            if (activeId != null) return;
            if (!string.IsNullOrEmpty(deviceId)) { activeId = deviceId; Claimed.Add(activeId); return; }
            foreach (string id in receiver.DeviceIds())
            {
                if (Claimed.Contains(id)) continue;
                activeId = id;
                Claimed.Add(id);
                Debug.Log($"{name}: puppet claimed phone '{id}'.", this);
                return;
            }
        }

        // reads keyboard stand-ins: m holds the mouth open and r recenters.
        private void ReadKeyboard(out bool mouth)
        {
            mouth = false;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return;
            mouth = kb.mKey.isPressed;
            if (kb.rKey.wasPressedThisFrame) Recenter();
#else
            mouth = Input.GetKey(KeyCode.M);
            if (Input.GetKeyDown(KeyCode.R)) Recenter();
#endif
        }

        // draws a debug read-out of the connection and sensor values in the game view.
        private void OnGUI()
        {
            if (!debugOverlay) return;
            string state = receiver == null ? "no ZigSimReceiver assigned" :
                           activeId == null ? "waiting for a phone (is ZIG SIM streaming to this port?)" :
                           !haveLast ? $"phone '{activeId}' claimed, no data yet" :
                           HasSignal ? $"phone '{activeId}' streaming" : $"phone '{activeId}' STALE ({last.SecondsSinceMessage:0.0}s since data)";
            string detail = haveLast
                ? $"quaternion {last.Quaternion.x:0.00} {last.Quaternion.y:0.00} {last.Quaternion.z:0.00} {last.Quaternion.w:0.00}\n" +
                  $"vertical accel {VerticalAccelG:+0.00;-0.00} G   (raw accel {last.Accel:0.00}, gravity {last.Gravity:0.00})\n" +
                  $"touch: {(touching ? "DOWN" : "-")}   last touch msg {Mathf.Min(last.SecondsSinceTouch, 99f):0.00}s ago   radius {last.TouchRadius:0.0}   mouth {(MouthHeld ? "OPEN" : "-")}"
                : "";
            GUI.Label(new Rect(10, 10, 800, 120), state + "\n" + detail);
        }
    }
}
