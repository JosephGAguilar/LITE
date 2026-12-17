using System;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// turns one ZIG SIM phone into an aim direction and a trigger. aim comes from either the phone's fused quaternion
// (steadiest) or gravity plus integrated gyro (no quaternion conventions needed, but yaw drifts slightly).
// aim is relative, so recenter while pointing at the middle of the stage. see the README to check conventions.
public class PhoneAimSource : MonoBehaviour, IAimSource
{
    // which sensors the aim is computed from.
    public enum AimMode { Quaternion, GravityGyro }

    [Header("Phone")]
    [SerializeField] private ZigSimReceiver receiver;
    [Tooltip("ZIG SIM device ID (it is logged to the Console when a phone first connects). " +
             "Leave blank to claim the first phone no other PhoneAimSource has claimed.")]
    [SerializeField] private string deviceId = "";

    [Header("Aim")]
    [SerializeField] private AimMode mode = AimMode.Quaternion;
    [Tooltip("Which edge of the phone is the barrel, in device coordinates. (0,1,0) = the top edge, like a " +
             "TV remote. (0,0,-1) = out the back of the phone, like an AR camera.")]
    [SerializeField] private Vector3 pointerAxis = Vector3.up;
    [Tooltip("Aim is relative to this object's forward (e.g. the StagePlane or the screen). Empty = world forward.")]
    [SerializeField] private Transform forwardReference;
    [SerializeField] private bool autoRecenterOnFirstSignal = true;
    [Tooltip("Higher = snappier, lower = steadier. 0 turns smoothing off.")]
    [SerializeField] private float smoothing = 25f;
    [SerializeField] private float staleAfterSeconds = 0.25f;

    [Header("Calibration toggles (see README)")]
    [SerializeField] private bool invertRotation;   // quaternion mode: the phone's quaternion is the inverse rotation.
    [SerializeField] private bool invertGravity;    // gravity-gyro mode: gravity points up in the data, not down.
    [SerializeField] private bool invertYaw;        // left and right are swapped.

    [Header("Trigger")]
    [SerializeField] private bool useTouch = true;
    [SerializeField] private bool useFlick = false;
    [Tooltip("Flick the phone (user acceleration above this many G) to fire.")]
    [SerializeField] private float flickThresholdG = 2.5f;
    [SerializeField] private float triggerCooldown = 0.15f;

    public event Action Fired;
    public bool HasSignal { get; private set; }
    public Vector3 Direction => forwardReference != null ? forwardReference.rotation * localAim : localAim;
    public string ActiveDeviceId => activeId;

    // phone ids already taken, so two aim sources never share one phone.
    private static readonly HashSet<string> Claimed = new HashSet<string>();

    private string activeId;
    private Vector3 localAim = Vector3.forward;
    private bool recenterRequested;
    private float yawOffset;        // quaternion mode.
    private float heading;          // gravity-gyro mode, in degrees clockwise from forward.
    private int lastTouchCount = -1;
    private float lastFireTime = -100f;

    // clears the claimed phones when play mode starts, in case domain reload is off.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Claimed.Clear();

    // optionally recenters as soon as the first data arrives.
    private void OnEnable()
    {
        recenterRequested = autoRecenterOnFirstSignal;
    }

    // releases this source's phone so another can claim it.
    private void OnDisable()
    {
        if (activeId != null) Claimed.Remove(activeId);
        activeId = null;
    }

    // makes the current pointing direction "straight ahead". callable from a gm console button.
    public void Recenter() => recenterRequested = true;

    // pulls the trigger from code, e.g. a console button or a test.
    public void Fire() => TryFire();

    // reads the phone's latest snapshot, updates the smoothed aim, and checks for trigger input.
    private void Update()
    {
        if (RecenterKeyDown()) Recenter();
        if (FireKeyDown()) TryFire();

        ResolveDevice();
        if (activeId == null || !receiver.TryGetSnapshot(activeId, out ZigSimSnapshot snap))
        {
            HasSignal = false;
            return;
        }

        bool haveData = mode == AimMode.Quaternion ? snap.HasQuaternion : (snap.HasGravity && snap.HasGyro);
        HasSignal = haveData && snap.SecondsSinceMessage < staleAfterSeconds;
        if (!HasSignal) return;

        Vector3 target = mode == AimMode.Quaternion ? FromQuaternion(snap) : FromGravityGyro(snap, Time.deltaTime);
        localAim = smoothing > 0f
            ? Vector3.Slerp(localAim, target, 1f - Mathf.Exp(-smoothing * Time.deltaTime))
            : target;

        // fire on a new touch and/or a flick.
        if (useTouch)
        {
            if (lastTouchCount >= 0 && snap.TouchCount != lastTouchCount) TryFire();
            lastTouchCount = snap.TouchCount;
        }
        if (useFlick && snap.HasAccel && snap.Accel.magnitude > flickThresholdG) TryFire();
    }

    // computes the aim from the phone's quaternion, relative to the recentered heading. mirrors tools/aim_math_check.py.
    private Vector3 FromQuaternion(ZigSimSnapshot snap)
    {
        Vector4 q = snap.Quaternion;
        if (invertRotation) { q.x = -q.x; q.y = -q.y; q.z = -q.z; }

        Vector3 reference = Rotate(q, pointerAxis.normalized);                    // in the phone's z-up reference frame.
        Vector3 unity = new Vector3(reference.x, reference.z, reference.y);       // swap y and z to get unity's y-up frame.

        // remove the heading captured at recenter, so "forward" is wherever the phone pointed then.
        float h = Mathf.Atan2(unity.x, unity.z) * Mathf.Rad2Deg;
        if (recenterRequested) { yawOffset = h; recenterRequested = false; }

        Vector3 aim = Quaternion.AngleAxis(-yawOffset, Vector3.up) * unity;
        if (invertYaw) aim.x = -aim.x;
        return aim.normalized;
    }

    // computes the aim from gravity (for elevation) and integrated gyro (for heading). mirrors tools/aim_math_check.py.
    private Vector3 FromGravityGyro(ZigSimSnapshot snap, float dt)
    {
        if (snap.Gravity.sqrMagnitude < 1e-6f) return localAim;

        Vector3 up = (invertGravity ? snap.Gravity : -snap.Gravity).normalized;    // ios gravity points down.
        Vector3 a = pointerAxis.normalized;
        float ua = Vector3.Dot(up, a);
        float elevation = Mathf.Asin(Mathf.Clamp(ua, -1f, 1f));

        if (recenterRequested) { heading = 0f; recenterRequested = false; }

        // the rate (counter-clockwise from above) at which the barrel's compass heading changes. rolling the phone
        // about the barrel gives exactly zero. the denominator is clamped for near-vertical pointing.
        float denom = Mathf.Max(1f - ua * ua, 0.01f);
        float ccw = (Vector3.Dot(up, snap.Gyro) - ua * Vector3.Dot(a, snap.Gyro)) / denom;
        heading += (invertYaw ? ccw : -ccw) * Mathf.Rad2Deg * dt;                  // unity heading grows clockwise.

        float h = heading * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(elevation) * Mathf.Sin(h), Mathf.Sin(elevation), Mathf.Cos(elevation) * Mathf.Cos(h));
    }

    // rotates v by q (v' = q v q*), written out so it doesn't depend on unity's handedness.
    private static Vector3 Rotate(Vector4 q, Vector3 v)
    {
        Vector3 u = new Vector3(q.x, q.y, q.z);
        Vector3 t = 2f * Vector3.Cross(u, v);
        return v + q.w * t + Vector3.Cross(u, t);
    }

    // claims the configured phone, or the first unclaimed phone heard if none is configured.
    private void ResolveDevice()
    {
        if (activeId != null) return;

        if (!string.IsNullOrEmpty(deviceId))
        {
            activeId = deviceId;
            Claimed.Add(activeId);
            return;
        }
        foreach (string id in receiver.DeviceIds())
        {
            if (Claimed.Contains(id)) continue;
            activeId = id;
            Claimed.Add(id);
            Debug.Log($"{name} claimed phone {id}");
            return;
        }
    }

    // raises Fired unless the last shot was within the cooldown.
    private void TryFire()
    {
        if (Time.time - lastFireTime < triggerCooldown) return;
        lastFireTime = Time.time;
        Fired?.Invoke();
    }

    // true on the frame r is pressed, for testing recenter from the keyboard with either input system.
    private static bool RecenterKeyDown()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.R);
#else
        return false;
#endif
    }

    // true on the frame space is pressed, for testing the trigger from the keyboard with either input system.
    private static bool FireKeyDown()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.Space);
#else
        return false;
#endif
    }
}
