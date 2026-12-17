using UnityEngine;

namespace LITE
{
    // the puppeteer. reads a hand controller and moves the puppet's visual child: tilting rotates it about the "hand",
    // moving up and down bounces it, and the mouth button opens the jaw. stage position comes from MarkerHitbox, not here.
    // hierarchy: MarkerHitbox -> visual (moved by this) -> kermit model + SpringLimbs + PuppetJaw.
    // the math is mirrored in tools/puppet_math_check.py.
    [DefaultExecutionOrder(0)]
    public class JoyConPuppetDriver : MonoBehaviour
    {
        // where the up/down acceleration comes from.
        public enum BounceSource { WorldFrame, DeviceHighPass, Off }

        // how the up/down acceleration is turned into a bounce.
        public enum BounceModel { HandFollow, SpringLag }

        [Header("Parts")]
        [Tooltip("The hand controller: a JoyConInput or a PhonePuppetInput (any component implementing IPuppetInput).")]
        [SerializeField] private MonoBehaviour inputSource;
        [Tooltip("The transform that rotates and bounces. Empty = this object.")]
        [SerializeField] private Transform visual;
        [SerializeField] private PuppetJaw jaw;

        [Header("Size")]
        [Tooltip("Scale the model to this height (world units) on Start. Kermit's FBX is about 10 units tall, " +
                 "so this saves hand-tuning the import scale. 0 = leave the scale alone.")]
        [SerializeField] private float fitHeight = 1.0f;
        [Tooltip("Rotation pivot, as a fraction of the puppet's height from its feet. A hand-puppet turns about " +
                 "the hand, roughly a third of the way up.")]
        [SerializeField, Range(0f, 1f)] private float pivotHeight01 = 0.35f;

        [Header("Rotation")]
        [Tooltip("1 = the puppet turns exactly as much as the Joy-Con. Above 1 exaggerates it for a big audience.")]
        [SerializeField, Range(0f, 3f)] private float rotationGain = 1f;
        [Tooltip("How fast the puppet catches up with the Joy-Con (per second). Lower = lazier, steadier.")]
        [SerializeField] private float rotationFollow = 18f;
        [Tooltip("Never tilt farther than this from upright (degrees), so he can't flip upside-down on stage.")]
        [SerializeField, Range(10f, 180f)] private float maxTiltDegrees = 70f;
        [Tooltip("Rotates the Joy-Con's axes into the puppet's. Leave at 0 until the calibration steps in the README.")]
        [SerializeField] private Vector3 frameFixEuler = Vector3.zero;
        [Tooltip("Flip an axis of the rotation if the puppet turns the wrong way (README step 3). Use 1 or -1.")]
        [SerializeField] private Vector3 axisSign = Vector3.one;

        [Header("Bounce")]
        [Tooltip("Where the up/down signal comes from. Leave on WorldFrame for the Joy-Con; the phone supplies its own.")]
        [SerializeField] private BounceSource bounceSource = BounceSource.WorldFrame;
        [Tooltip("HandFollow: Kermit tracks your hand's up/down position, like a hand puppet being bobbed (use this). " +
                 "SpringLag: the old inertial model, where he sags when you accelerate; it responds to speed, not position.")]
        [SerializeField] private BounceModel bounceModel = BounceModel.HandFollow;
        [Tooltip("Tick if Kermit moves OPPOSITE to your hand (up when you go down).")]
        [SerializeField] private bool invertBounce;
        [Header("HandFollow")]
        [Tooltip("1 = Kermit moves as far as your hand does, as a 50 cm hand puppet would; scaled with his size. 1.5 to 2 reads better from far away.")]
        [SerializeField, Range(0.2f, 4f)] private float followGain = 1f;
        [Tooltip("Slow lifts and sags are ignored below this many cycles per second (it is what stops drift). Bobbing at 1.5 Hz and faster " +
                 "is followed at close to full size. Lower = also follows slower bobs but drifts more.")]
        [SerializeField, Range(0.2f, 1.5f)] private float followHighPassHz = 0.5f;
        [Tooltip("0.5 is a good balance. Lower follows slow bobs better but can overshoot.")]
        [SerializeField, Range(0.2f, 1.2f)] private float followDamping = 0.5f;
        [Tooltip("Hand accelerations below this many G are ignored, so sensor noise and small gravity-removal errors don't drift him.")]
        [SerializeField] private float followDeadzoneG = 0.03f;

        [Header("SpringLag (old model)")]
        [Tooltip("Hand accelerations below this many G are ignored.")]
        [SerializeField] private float bounceDeadzoneG = 0.12f;
        [Tooltip("Exaggeration of the bounce. 1 = what real inertia would do to something held loosely.")]
        [SerializeField] private float bounceGain = 3f;
        [Tooltip("How springy the puppet's body is on the hand (cycles per second).")]
        [SerializeField] private float bounceHz = 3f;
        [Tooltip("Damping ratio. 0.25 = bouncy, 1 = no overshoot.")]
        [SerializeField, Range(0.05f, 1.5f)] private float bounceDamping = 0.3f;

        [Header("Bounce limit")]
        [Tooltip("Largest bounce, as a fraction of the puppet's height.")]
        [SerializeField, Range(0.01f, 0.5f)] private float maxBounce01 = 0.2f;

        [Header("Mouth")]
        [SerializeField] private bool buzzWhenMouthCloses = true;

        private IPuppetInput input;

        // read-outs for a console panel or debugging.
        public Quaternion PuppetRotation { get; private set; } = Quaternion.identity;
        public float BounceOffset { get; private set; }
        public float MouthOpen01 => jaw != null ? jaw.Current01 : 0f;

        private Quaternion restLocalRot;
        private Vector3 restLocalPos;
        private Vector3 pivotLocal;          // the pivot, in the visual's own (unscaled) axes.
        private float heightWorld = 1f;

        private bool haveReference;
        private Quaternion refOrientation = Quaternion.identity;
        private Quaternion smoothDelta = Quaternion.identity;
        private float bounceX, bounceV;
        private bool prevMouth;

        // fills in the input source, visual and jaw when the component is first added.
        private void Reset()
        {
            inputSource = FindSource();
            visual = transform;
            jaw = GetComponentInChildren<PuppetJaw>();
        }

        private bool subscribed;

        // subscribes to the input's recenter event.
        private void OnEnable() => Subscribe();

        // unsubscribes from the input's recenter event.
        private void OnDisable()
        {
            if (input != null && subscribed) input.Recentered -= OnRecentered;
            subscribed = false;
        }

        // resolves the input source as an IPuppetInput and subscribes to it once.
        private void Subscribe()
        {
            input = inputSource as IPuppetInput;
            if (input != null && !subscribed) { input.Recentered += OnRecentered; subscribed = true; }
        }

        // finds any component in the scene that implements IPuppetInput (a Joy-Con or a phone).
        private static MonoBehaviour FindSource()
        {
#if UNITY_2023_1_OR_NEWER
            MonoBehaviour[] all = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
#else
            MonoBehaviour[] all = FindObjectsOfType<MonoBehaviour>();
#endif
            foreach (MonoBehaviour m in all)
                if (m is IPuppetInput) return m;
            return null;
        }

        // finds a missing input source, scales the model to fitHeight, and records the rest pose and pivot.
        private void Start()
        {
            if (visual == null) visual = transform;
            if (inputSource == null)
            {
                // fall back to an input source found in the scene.
                inputSource = FindSource();
                if (inputSource != null) Debug.Log($"JoyConPuppetDriver: no Input Source assigned, using {inputSource.GetType().Name} found in the scene.", this);
            }
            Subscribe();
            if (input == null)
            {
                Debug.LogError("JoyConPuppetDriver: assign an Input Source (a JoyConInput or a PhonePuppetInput).", this);
                enabled = false;
                return;
            }

            if (fitHeight > 0f)
            {
                float h = MeasureHeight();
                if (h > 1e-4f) visual.localScale *= fitHeight / h;
            }
            heightWorld = fitHeight > 0f ? fitHeight : Mathf.Max(MeasureHeight(), 0.01f);

            restLocalRot = visual.localRotation;
            restLocalPos = visual.localPosition;
            pivotLocal = Vector3.up * (pivotHeight01 * heightWorld);          // in parent-scale units (already multiplied by scale).
        }

        // makes the controller's current orientation the neutral pose.
        private void OnRecentered()
        {
            haveReference = true;
            refOrientation = input.Orientation;
            smoothDelta = Quaternion.identity;
        }

        // drives the jaw, rotation and bounce from the controller each frame.
        private void Update()
        {
            // the mouth goes first: it only needs the button, so it works even without motion data.
            bool mouth = input.MouthHeld;
            if (jaw != null) jaw.Open01 = mouth ? 1f : 0f;
            if (buzzWhenMouthCloses && prevMouth && !mouth) input.Pulse(0.06f, 0.6f);
            prevMouth = mouth;

            if (!input.HasSignal) return;                                     // no controller yet, so hold the rest pose.
            if (!haveReference) OnRecentered();                               // the first frame with a signal is neutral.

            float dt = Time.deltaTime;

            // rotation: how far the controller has turned since recenter, converted and smoothed.
            Quaternion delta = input.Orientation * Quaternion.Inverse(refOrientation);
            delta = ConvertDelta(delta);
            smoothDelta = Quaternion.Slerp(smoothDelta, delta, 1f - Mathf.Exp(-rotationFollow * dt));
            PuppetRotation = smoothDelta;

            // bounce: pick the acceleration source, then step the chosen bounce model.
            float aG = bounceSource switch
            {
                BounceSource.WorldFrame => input.GravityKnown ? input.VerticalAccelG : 0f,
                BounceSource.DeviceHighPass => input.VerticalAccelDeviceHighPassG,
                _ => 0f
            };
            if (invertBounce) aG = -aG;
            if (bounceModel == BounceModel.HandFollow) StepFollow(ApplyDeadzone(aG, followDeadzoneG), dt);
            else StepBounce(ApplyDeadzone(aG, bounceDeadzoneG), dt);

            // apply: rotate about the pivot, then bounce up and down.
            Quaternion qv = smoothDelta * restLocalRot;
            visual.localRotation = qv;
            // keep the pivot point fixed while the body rotates around it.
            Vector3 pivotRest = restLocalRot * pivotLocal;
            Vector3 pivotNow = qv * pivotLocal;
            visual.localPosition = restLocalPos + (pivotRest - pivotNow) + Vector3.up * BounceOffset;

        }

        // converts a controller turn into a puppet turn: re-expresses it in the puppet's axes, flips axes as needed,
        // applies the gain, and caps the tilt. works on the rotation vector (axis * angle) to avoid euler gimbal jumps.
        private Quaternion ConvertDelta(Quaternion delta)
        {
            delta.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            if (float.IsNaN(axis.x) || axis.sqrMagnitude < 1e-8f) return Quaternion.identity;

            Vector3 rv = axis.normalized * (angle * Mathf.Deg2Rad);           // rotation vector, in radians.
            rv = Quaternion.Euler(frameFixEuler) * rv;
            rv = new Vector3(rv.x * axisSign.x, rv.y * axisSign.y, rv.z * axisSign.z) * rotationGain;

            float mag = rv.magnitude;
            float cap = maxTiltDegrees * Mathf.Deg2Rad;
            if (mag > cap) { rv *= cap / mag; mag = cap; }
            return mag < 1e-6f ? Quaternion.identity : Quaternion.AngleAxis(mag * Mathf.Rad2Deg, rv / mag);
        }

        // the hand-follow bounce. integrates hand acceleration twice into position, with a weak spring and damper so
        // it doesn't drift: x'' = a_hand - 2 z w x' - w^2 x, where w = 2 pi * followHighPassHz. this high-pass filters
        // position, so quick bobs come through near full size and slow lifts and sensor bias fade away.
        private void StepFollow(float accelG, float dt)
        {
            float w = 2f * Mathf.PI * followHighPassHz;
            float a = accelG * 9.81f;
            float scale = followGain * heightWorld / 0.5f;                     // converts metres of hand to world units of puppet.
            float limitMeters = maxBounce01 * heightWorld / Mathf.Max(scale, 1e-4f);

            // integrate in small substeps so a slow frame can't destabilise it, clamping at the bounce limit.
            int n = Mathf.Max(1, Mathf.CeilToInt(dt / 0.004f));
            float h = dt / n;
            for (int i = 0; i < n; i++)
            {
                float acc = a - 2f * followDamping * w * bounceV - w * w * bounceX;
                bounceV += acc * h;
                bounceX += bounceV * h;
                if (bounceX > limitMeters) { bounceX = limitMeters; if (bounceV > 0f) bounceV = 0f; }
                if (bounceX < -limitMeters) { bounceX = -limitMeters; if (bounceV < 0f) bounceV = 0f; }
            }
            BounceOffset = bounceX * scale;
        }

        // zeroes values inside the deadzone and shifts the rest toward zero so there's no jump at the edge.
        private static float ApplyDeadzone(float v, float dz)
        {
            float a = Mathf.Abs(v);
            return a <= dz ? 0f : Mathf.Sign(v) * (a - dz);
        }

        // the older spring-lag bounce: a mass on a spring held by the hand, x'' = -w^2 x - 2 z w x' - gain * a_hand.
        // a steady upward acceleration squashes the puppet down; letting go makes it ring. uses semi-implicit euler substeps.
        private void StepBounce(float accelG, float dt)
        {
            float w = 2f * Mathf.PI * bounceHz;
            float aWorld = accelG * 9.81f * bounceGain;                        // m/s^2, in the puppet's own units (hence the gain).
            float limit = maxBounce01 * heightWorld;
            int n = Mathf.Max(1, Mathf.CeilToInt(dt / 0.004f));
            float h = dt / n;
            for (int i = 0; i < n; i++)
            {
                float acc = -w * w * bounceX - 2f * bounceDamping * w * bounceV - aWorld;
                bounceV += acc * h;
                bounceX += bounceV * h;
                if (bounceX > limit) { bounceX = limit; if (bounceV > 0f) bounceV = 0f; }
                if (bounceX < -limit) { bounceX = -limit; if (bounceV < 0f) bounceV = 0f; }
            }
            BounceOffset = bounceX;
        }

        // measures the model's height from the combined bounds of its skinned meshes.
        private float MeasureHeight()
        {
            var renderers = visual.GetComponentsInChildren<SkinnedMeshRenderer>();
            if (renderers.Length == 0) return 0f;
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b.size.y;
        }
    }
}
