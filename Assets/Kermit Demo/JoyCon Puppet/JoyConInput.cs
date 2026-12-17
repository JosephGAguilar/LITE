using System;
using System.Linq;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Haptics;
#endif

namespace LITE
{
    // reads one Joy-Con through the UnityJoyCon package (https://github.com/tuatmcc/UnityJoyCon). the device and its
    // controls are found by name, so this compiles without the package. if a control name is wrong, the console lists
    // the device's real controls. not tested on a real Joy-Con, and sensor units are not assumed.
    public class JoyConInput : MonoBehaviour, IPuppetInput
    {
        // which Joy-Con to read.
        public enum Hand { Right, Left }

        [SerializeField] private Hand hand = Hand.Right;

        [Header("Control names (UnityJoyCon sample scripts use these)")]
        [Tooltip("Held = mouth open. ZR on the right Joy-Con, ZL on the left.")]
        [SerializeField] private string mouthControl = "rightTrigger";
        [Tooltip("Pressed = recenter the rotation (and the beam, if used).")]
        [SerializeField] private string recenterControl = "buttonWest";
        [Tooltip("Pressed = fire. R on the right Joy-Con, L on the left.")]
        [SerializeField] private string fireControl = "rightShoulder";
        [SerializeField] private string rotationControl = "rotation";
        [SerializeField] private string accelerationControl = "acceleration";
        [SerializeField] private string angularVelocityControl = "angularVelocity";

        [Header("Debug")]
        [Tooltip("A small read-out in the Game view (Display 1 only, so never on the audience screen). Handy while calibrating; turn off for the show.")]
        [SerializeField] private bool debugOverlay = true;
        [SerializeField] private bool logControlsWhenMissing = true;
        [Tooltip("Keyboard stand-ins when no Joy-Con is connected: hold M for the mouth, R recenters, Space fires.")]
        [SerializeField] private bool keyboardFallback = true;

        // the latest readings. orientation is in the package's own frame; recentering makes any pose neutral.
        public bool Connected { get; private set; }
        public Quaternion Orientation { get; private set; } = Quaternion.identity;
        public Vector3 Acceleration { get; private set; }
        public Vector3 AngularVelocity { get; private set; }
        public bool MouthHeld { get; private set; }
        public bool FireHeld { get; private set; }

        // unit vector pointing up in the orientation's frame, learned while the Joy-Con is held still.
        public Vector3 WorldUp { get; private set; } = Vector3.up;
        // the accelerometer's magnitude at rest, in the package's units (about 1 for g, 9.8 for m/s^2).
        public float GravityMagnitude { get; private set; }
        public bool GravityKnown { get; private set; }

        // true when a Joy-Con is connected or the keyboard rig is driving. only the bounce also needs GravityKnown.
        public bool HasSignal => Connected || usingKeyboard;

        // up/down hand acceleration in g with gravity removed. VerticalAccelG rotates the reading into the world using
        // orientation; VerticalAccelDeviceHighPassG high-passes it in the device frame instead (see README, "bounce looks wrong").
        public float VerticalAccelG { get; private set; }
        public float VerticalAccelDeviceHighPassG { get; private set; }

        public event Action Recentered;
        public event Action Fired;

        public Hand Handedness => hand;

#if ENABLE_INPUT_SYSTEM
        private InputDevice device;
        private InputControl<Quaternion> rotationCtl;
        private InputControl<Vector3> accelCtl;
        private InputControl<Vector3> gyroCtl;
        private InputControl mouthCtl, recenterCtl, fireCtl;
        private bool loggedMissing;
        private float nextScan;
#endif
        private bool prevFire;
        private bool usingKeyboard;
        private float rumbleUntil;

        // the gravity learning window.
        private bool learning = true;
        private float learnRequested = -1f;      // when learning was (re)started; after a few seconds a noisy average is accepted.
        private bool warnedZeroAccel;
        private float learnStart = -1f;
        private Vector3 learnSum;
        private float learnMagSum, learnMagMin, learnMagMax;
        private int learnCount;
        private const float LearnSeconds = 0.4f;

        // the device-frame high-pass filter.
        private Vector3 gravityLow;
        private bool gravityLowInit;
        [Tooltip("Time constant (seconds) of the slow gravity tracker used by DeviceHighPass.")]
        [SerializeField] private float deviceGravityTau = 0.35f;

        // the keyboard test rig.
        private Vector2 kbEuler;
        private float kbBounceT = -1f;

        // sets the control names for the chosen hand when the component is first added.
        private void Reset()
        {
            ApplyHandDefaults();
        }

        // sets the control names for the chosen hand. right: zr mouth, x recenter, r fire. left: zl, capture, l.
        [ContextMenu("Apply control-name defaults for this hand")]
        public void ApplyHandDefaults()
        {
            if (hand == Hand.Right)
            {
                mouthControl = "rightTrigger";
                recenterControl = "buttonWest";
                fireControl = "rightShoulder";
            }
            else
            {
                mouthControl = "leftTrigger";
                recenterControl = "captureButton";
                fireControl = "leftShoulder";
            }
        }

        // makes the current pose neutral and relearns gravity. callable from a gm console button.
        public void Recenter()
        {
            RelearnGravity();
            Recentered?.Invoke();
        }

        // restarts gravity learning. hold the Joy-Con still for half a second while it runs.
        public void RelearnGravity()
        {
            learning = true;
            learnStart = -1f;
            learnRequested = -1f;
            GravityKnown = false;
        }

        // a short buzz, e.g. when the mouth snaps shut, using the input system's rumble interface.
        public void Pulse(float seconds = 0.06f, float strength = 0.6f)
        {
#if ENABLE_INPUT_SYSTEM
            if (device is IDualMotorRumble rumble)
            {
                rumble.SetMotorSpeeds(strength, 0f);
                rumbleUntil = Time.unscaledTime + seconds;
            }
#endif
        }

        // stops any rumble.
        private void OnDisable()
        {
#if ENABLE_INPUT_SYSTEM
            if (device is IHaptics h) h.ResetHaptics();
#endif
        }

        // finds the Joy-Con, reads its sensors and buttons, and falls back to the keyboard when none is connected.
        private void Update()
        {
#if ENABLE_INPUT_SYSTEM
            if (device != null && !device.added) { device = null; Connected = false; RelearnGravity(); }   // unplugged or disconnected.
            if (device == null && Time.unscaledTime >= nextScan)
            {
                // look for the device once a second until it appears.
                nextScan = Time.unscaledTime + 1f;
                TryFindDevice();
            }

            // end a rumble pulse once its time is up.
            if (rumbleUntil > 0f && Time.unscaledTime > rumbleUntil)
            {
                rumbleUntil = 0f;
                if (device is IHaptics h) h.ResetHaptics();
            }

            if (device != null)
            {
                usingKeyboard = false;
                if (rotationCtl != null) Orientation = rotationCtl.ReadValue();
                if (accelCtl != null) Acceleration = accelCtl.ReadValue();
                if (gyroCtl != null) AngularVelocity = gyroCtl.ReadValue();
                ProcessMotion();

                // buttons: mouth is held, fire triggers on the press edge, recenter on the press frame.
                MouthHeld = IsDown(mouthCtl);
                bool fire = IsDown(fireCtl);
                if (fire && !prevFire) Fired?.Invoke();
                prevFire = fire;
                FireHeld = fire;
                if (recenterCtl is UnityEngine.InputSystem.Controls.ButtonControl b && b.wasPressedThisFrame) Recenter();
                return;
            }
#endif
            Connected = false;
            if (keyboardFallback) ReadKeyboard();
        }

#if ENABLE_INPUT_SYSTEM
        // true if the control is a button that is currently pressed.
        private static bool IsDown(InputControl c) => c is UnityEngine.InputSystem.Controls.ButtonControl b && b.isPressed;

        // finds the Joy-Con by type name and looks up its controls by name, logging any that don't match.
        private void TryFindDevice()
        {
            string typeName = hand == Hand.Right ? "SwitchJoyConRightHID" : "SwitchJoyConLeftHID";
            device = InputSystem.devices.FirstOrDefault(d => d.GetType().Name == typeName);
            if (device == null) return;

            rotationCtl = device.TryGetChildControl(rotationControl) as InputControl<Quaternion>;
            accelCtl = device.TryGetChildControl(accelerationControl) as InputControl<Vector3>;
            gyroCtl = device.TryGetChildControl(angularVelocityControl) as InputControl<Vector3>;
            mouthCtl = device.TryGetChildControl(mouthControl);
            recenterCtl = device.TryGetChildControl(recenterControl);
            fireCtl = device.TryGetChildControl(fireControl);
            Connected = true;
            Debug.Log($"JoyConInput: found {typeName} ({device.description.product}).", this);

            // if any name didn't match, list every control the device really has so the name can be fixed.
            bool missing = rotationCtl == null || accelCtl == null || gyroCtl == null ||
                           mouthCtl == null || recenterCtl == null || fireCtl == null;
            if (missing && logControlsWhenMissing && !loggedMissing)
            {
                loggedMissing = true;
                Debug.LogWarning("JoyConInput: some control names did not match. Missing: " +
                    $"{(rotationCtl == null ? rotationControl + " " : "")}{(accelCtl == null ? accelerationControl + " " : "")}" +
                    $"{(gyroCtl == null ? angularVelocityControl + " " : "")}{(mouthCtl == null ? mouthControl + " " : "")}" +
                    $"{(recenterCtl == null ? recenterControl + " " : "")}{(fireCtl == null ? fireControl : "")}\n" +
                    "Controls on this device: " + string.Join(", ", device.allControls.Select(c => c.path.Replace(device.path + "/", ""))), this);
            }
        }
#endif

        // draws a debug read-out of the connection, gravity and sensor values in the game view.
        private void OnGUI()
        {
            if (!debugOverlay) return;
            string state = Connected ? $"Joy-Con ({hand}) connected" : (usingKeyboard ? "no Joy-Con: keyboard rig (M mouth, arrows tilt, B bounce, R recenter)" : "no Joy-Con found");
            string unit = !GravityKnown ? "learning gravity: hold still" :
                          GravityMagnitude < 3f ? $"gravity reads {GravityMagnitude:0.00}  (units look like G)" :
                          $"gravity reads {GravityMagnitude:0.0}  (units look like m/s^2)";
            GUI.Label(new Rect(10, 10, 760, 140),
                $"{state}\n{unit}\nvertical accel {VerticalAccelG:+0.00;-0.00} G   (device high-pass {VerticalAccelDeviceHighPassG:+0.00;-0.00})\n" +
                $"orientation euler {Orientation.eulerAngles:0}   mouth {(MouthHeld ? "OPEN" : "-")}\n" +
                $"raw acceleration {Acceleration:0.00}   raw angular velocity {AngularVelocity:0.00}");
        }

        // simulates a Joy-Con from the keyboard: m mouth, arrows tilt and turn, b bounces, r recenters, space fires.
        private void ReadKeyboard()
        {
            usingKeyboard = true;
            float h = 0f, v = 0f; bool m = false, r = false, f = false, b = false;
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) { usingKeyboard = false; return; }
            h = (kb.rightArrowKey.isPressed ? 1f : 0f) - (kb.leftArrowKey.isPressed ? 1f : 0f);
            v = (kb.upArrowKey.isPressed ? 1f : 0f) - (kb.downArrowKey.isPressed ? 1f : 0f);
            m = kb.mKey.isPressed; r = kb.rKey.wasPressedThisFrame; f = kb.spaceKey.wasPressedThisFrame; b = kb.bKey.wasPressedThisFrame;
#else
            h = Input.GetAxisRaw("Horizontal"); v = Input.GetAxisRaw("Vertical");
            m = Input.GetKey(KeyCode.M); r = Input.GetKeyDown(KeyCode.R); f = Input.GetKeyDown(KeyCode.Space); b = Input.GetKeyDown(KeyCode.B);
#endif
            MouthHeld = m;
            if (r) Recenter();
            if (f) Fired?.Invoke();

            // build an orientation from the arrow keys, with gravity assumed to be straight down.
            kbEuler.x = Mathf.Clamp(kbEuler.x + v * 90f * Time.deltaTime, -80f, 80f);   // pitch.
            kbEuler.y += h * 120f * Time.deltaTime;                                       // yaw.
            Orientation = Quaternion.Euler(-kbEuler.x, kbEuler.y, 0f);
            GravityKnown = true; WorldUp = Vector3.up; GravityMagnitude = 1f;

            // a bounce is a short burst of upward acceleration followed by the same downward.
            if (b) kbBounceT = 0f;
            if (kbBounceT >= 0f)
            {
                kbBounceT += Time.deltaTime;
                VerticalAccelG = kbBounceT < 0.12f ? 2f : kbBounceT < 0.24f ? -2f : 0f;
                if (kbBounceT > 0.24f) kbBounceT = -1f;
            }
            else VerticalAccelG = 0f;
            VerticalAccelDeviceHighPassG = VerticalAccelG;
        }

        // learns gravity from a still moment, then derives the hand's vertical acceleration every frame.
        private void ProcessMotion()
        {
            Vector3 aw = Orientation * Acceleration;
            float mag = Acceleration.magnitude;

            if (learning)
            {
                // accumulate readings over the learning window, tracking the spread to judge whether it was still.
                if (learnRequested < 0f) learnRequested = Time.unscaledTime;
                if (learnStart < 0f) { learnStart = Time.unscaledTime; learnSum = Vector3.zero; learnMagSum = 0f; learnCount = 0; learnMagMin = float.MaxValue; learnMagMax = 0f; }
                learnSum += aw; learnMagSum += mag; learnCount++;
                learnMagMin = Mathf.Min(learnMagMin, mag); learnMagMax = Mathf.Max(learnMagMax, mag);
                if (Time.unscaledTime - learnStart >= LearnSeconds && learnCount > 5)
                {
                    float mean = learnMagSum / learnCount;
                    if (mean <= 1e-4f)
                    {
                        // the accelerometer reads zero, so there's nothing to learn. rotation and buttons still work.
                        if (!warnedZeroAccel)
                        {
                            warnedZeroAccel = true;
                            Debug.LogWarning("JoyConInput: the acceleration control reads zero, so bounce is off. Rotation and buttons still work. " +
                                             "Check the control name, and that the package's own JoyConSample scene shows acceleration.", this);
                        }
                        learnStart = -1f;
                    }
                    else
                    {
                        bool still = (learnMagMax - learnMagMin) < 0.15f * mean;
                        bool gaveUpWaiting = Time.unscaledTime - learnRequested > 3f;     // a noisy sensor still gives a usable average.
                        if (still || gaveUpWaiting)
                        {
                            WorldUp = (learnSum / learnCount).normalized;
                            GravityMagnitude = mean;
                            GravityKnown = true;
                            learning = false;
                            if (!still) Debug.Log("JoyConInput: gravity learned from a noisy reading (the Joy-Con was moving or the sensor is noisy). Recenter while holding still to refine it.", this);
                        }
                        else learnStart = -1f;                                            // it was moving, so try again.
                    }
                }
            }

            // world-frame vertical acceleration: subtract learned gravity and project onto up.
            if (GravityKnown)
            {
                Vector3 lin = aw - WorldUp * GravityMagnitude;
                VerticalAccelG = Vector3.Dot(lin, WorldUp) / GravityMagnitude;
            }
            else VerticalAccelG = 0f;

            // device-frame alternative with no orientation or learning: track gravity with a slow low-pass,
            // then project the remaining acceleration onto it.
            if (!gravityLowInit) { gravityLow = Acceleration; gravityLowInit = true; }
            float k = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, deviceGravityTau));
            gravityLow = Vector3.Lerp(gravityLow, Acceleration, k);
            float gm = gravityLow.magnitude;
            VerticalAccelDeviceHighPassG = gm > 1e-4f ? Vector3.Dot(Acceleration - gravityLow, gravityLow / gm) / gm : 0f;
        }
    }
}
