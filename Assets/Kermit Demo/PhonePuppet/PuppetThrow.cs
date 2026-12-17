using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace LITE
{
    // throws the puppet: he's tossed forward, tumbles, and falls off the bottom of the screen. Throw() pauses tracking
    // and the driver and flies the MarkerHitbox root on an arc; Return() puts him back. needs a camera that sees the
    // floor from the front or side; maxFlightSeconds ends the throw otherwise. optional buttons are wired automatically.
    public class PuppetThrow : MonoBehaviour
    {
        // which way the puppet is thrown.
        public enum Toward { TowardCamera, AlongReference }

        [Header("What to throw")]
        [Tooltip("The top of the puppet: the object with MarkerHitbox on it (the parent of the Visual and Kermit).")]
        [SerializeField] private Transform root;
        [Tooltip("The camera the audience sees. Empty = the main camera.")]
        [SerializeField] private Camera viewCamera;
        [Tooltip("Switched off during the throw so nothing fights the flight: the MarkerHitbox and the JoyConPuppetDriver.")]
        [SerializeField] private Behaviour[] pauseWhileThrown;
        [Tooltip("Stops him triggering ZoneTriggers while he flies.")]
        [SerializeField] private bool disableCollidersWhileThrown = true;

        [Header("The throw")]
        [SerializeField] private Toward direction = Toward.TowardCamera;
        [Tooltip("For Along Reference: he is thrown along this object's forward direction (flattened to the floor).")]
        [SerializeField] private Transform directionReference;
        [Tooltip("Sideways bias in degrees. Positive = toward the right of the throw direction.")]
        [SerializeField] private float yawDegrees = 0f;
        [Tooltip("Metres per second forward. 'Slightly' is 1 to 2.")]
        [SerializeField] private float forwardSpeed = 1.5f;
        [Tooltip("Metres per second up. This is the little hop at the start of the throw.")]
        [SerializeField] private float upSpeed = 2.2f;
        [Tooltip("1 = real gravity. Lower is floatier and gives the limbs more time to flail.")]
        [SerializeField] private float gravityScale = 1f;

        [Header("Tumble")]
        [Tooltip("Forward somersault speed. Negative flips backward. 0 = no tumble.")]
        [SerializeField] private float tumbleDegreesPerSecond = 220f;
        [Tooltip("Random extra roll and twist, so no two throws look the same.")]
        [SerializeField] private float rollJitterDegrees = 60f;
        [SerializeField] private float twistJitterDegrees = 40f;

        [Header("Ending")]
        [Tooltip("Hide him once he's off screen, so he can't show up on another camera.")]
        [SerializeField] private bool hideWhenGone = true;
        [Tooltip("Bring him back by himself this many seconds after he leaves the screen. 0 = wait for Return().")]
        [SerializeField] private float autoReturnSeconds = 0f;
        [Tooltip("Safety stop, in case the camera never loses sight of him.")]
        [SerializeField] private float maxFlightSeconds = 4f;
        [Tooltip("Never count him as off screen before this many seconds.")]
        [SerializeField] private float minFlightSeconds = 0.25f;

        [Header("Optional buttons")]
        [SerializeField] private Button throwButton;
        [SerializeField] private Button returnButton;

        private enum State { Idle, Flying, Gone }

        public bool IsThrown => state != State.Idle;
        public event Action Thrown;
        public event Action OffScreen;
        public event Action Returned;

        private State state = State.Idle;
        private Vector3 velocity, comWorld, comLocal, spinDegrees;
        private Quaternion rot;
        private float flightTime, goneTime;

        private Vector3 savedPos;
        private Quaternion savedRot;
        private Renderer[] renderers = new Renderer[0];
        private Collider[] colliders = new Collider[0];
        private bool[] colliderWas = new bool[0];
        private bool[] behaviourWas = new bool[0];
        private Rigidbody body;
        private RigidbodyInterpolation interpolationWas;
        private readonly Plane[] planes = new Plane[6];

        // fills in references from the scene when the component is first added.
        private void Reset() => AutoFill();

        // finds the puppet driver and its MarkerHitbox, and sets them as the root and the things to pause.
        [ContextMenu("Auto fill from the scene")]
        public void AutoFill()
        {
#if UNITY_2023_1_OR_NEWER
            var driver = FindFirstObjectByType<JoyConPuppetDriver>();
#else
            var driver = FindObjectOfType<JoyConPuppetDriver>();
#endif
            if (driver == null) return;
            var hitbox = driver.GetComponentInParent<MarkerHitbox>();
            root = hitbox != null ? hitbox.transform : driver.transform;
            var list = new List<Behaviour> { driver };
            if (hitbox != null) list.Add(hitbox);
            pauseWhileThrown = list.ToArray();
        }

        // wires the optional throw and return buttons.
        private void OnEnable()
        {
            if (throwButton != null) throwButton.onClick.AddListener(Throw);
            if (returnButton != null) returnButton.onClick.AddListener(Return);
        }

        // unwires the optional buttons.
        private void OnDisable()
        {
            if (throwButton != null) throwButton.onClick.RemoveListener(Throw);
            if (returnButton != null) returnButton.onClick.RemoveListener(Return);
        }

        // throws the puppet. does nothing if he has already been thrown.
        public void Throw()
        {
            if (state != State.Idle) return;
            if (root == null) { Debug.LogError("PuppetThrow: assign Root (the MarkerHitbox object).", this); return; }
            Camera cam = ActiveCamera();

            savedPos = root.position;
            savedRot = root.rotation;
            renderers = root.GetComponentsInChildren<Renderer>(true);

            // pause whatever else moves him, remembering what was on.
            behaviourWas = new bool[pauseWhileThrown.Length];
            for (int i = 0; i < pauseWhileThrown.Length; i++)
            {
                if (pauseWhileThrown[i] == null) continue;
                behaviourWas[i] = pauseWhileThrown[i].enabled;
                pauseWhileThrown[i].enabled = false;
            }
            if (disableCollidersWhileThrown)
            {
                colliders = root.GetComponentsInChildren<Collider>();
                colliderWas = new bool[colliders.Length];
                for (int i = 0; i < colliders.Length; i++) { colliderWas[i] = colliders[i].enabled; colliders[i].enabled = false; }
            }
            body = root.GetComponent<Rigidbody>();
            if (body != null) { interpolationWas = body.interpolation; body.interpolation = RigidbodyInterpolation.None; }

            // spin about his middle, not his feet, so the tumble looks like a thrown body.
            comWorld = CenterOfBody();
            comLocal = root.InverseTransformPoint(comWorld);
            rot = root.rotation;

            // set the launch velocity and a somersault spin with a little random roll and twist.
            Vector3 dir = FlatDirection(cam);
            velocity = dir * forwardSpeed + Vector3.up * upSpeed;
            Vector3 flipAxis = Vector3.Cross(Vector3.up, dir);          // a positive angle tips his head toward the throw direction.
            spinDegrees = flipAxis * tumbleDegreesPerSecond
                        + dir * UnityEngine.Random.Range(-rollJitterDegrees, rollJitterDegrees)
                        + Vector3.up * UnityEngine.Random.Range(-twistJitterDegrees, twistJitterDegrees);

            flightTime = 0f;
            state = State.Flying;
            Thrown?.Invoke();
        }

        // puts him back where he stood and restores everything that was paused.
        public void Return()
        {
            if (state == State.Idle) return;

            foreach (Renderer r in renderers) if (r != null) r.enabled = true;
            if (disableCollidersWhileThrown)
                for (int i = 0; i < colliders.Length; i++) if (colliders[i] != null) colliders[i].enabled = colliderWas[i];
            if (body != null) body.interpolation = interpolationWas;

            root.SetPositionAndRotation(savedPos, savedRot);
            Physics.SyncTransforms();

            // the jump back exceeds SpringLimbs' teleport distance, so his limbs reset instead of whipping.
            for (int i = 0; i < pauseWhileThrown.Length; i++)
                if (pauseWhileThrown[i] != null) pauseWhileThrown[i].enabled = behaviourWas[i];

            state = State.Idle;
            Returned?.Invoke();
        }

        // one button for both: throws him, or brings him back.
        public void ThrowOrReturn()
        {
            if (state == State.Idle) Throw(); else Return();
        }

        // advances the flight each frame and ends it once he leaves the screen; handles auto-return while gone.
        private void Update()
        {
            if (state == State.Gone)
            {
                goneTime += Time.deltaTime;
                if (autoReturnSeconds > 0f && goneTime >= autoReturnSeconds) Return();
                return;
            }
            if (state != State.Flying) return;

            float dt = Time.deltaTime;
            flightTime += dt;

            // move the centre of the body along a ballistic arc.
            velocity += Physics.gravity * gravityScale * dt;
            comWorld += velocity * dt;

            // spin, then shift the root so the centre of the body stays on the arc.
            float angle = spinDegrees.magnitude * dt;
            if (angle > 1e-5f) rot = Quaternion.AngleAxis(angle, spinDegrees.normalized) * rot;

            root.rotation = rot;
            root.position += comWorld - root.TransformPoint(comLocal);

            if (flightTime >= maxFlightSeconds || (flightTime >= minFlightSeconds && !AnyRendererVisible(ActiveCamera())))
                Finish();
        }

        // ends the flight, optionally hides him, and raises OffScreen.
        private void Finish()
        {
            state = State.Gone;
            goneTime = 0f;
            if (hideWhenGone) foreach (Renderer r in renderers) if (r != null) r.enabled = false;
            OffScreen?.Invoke();
        }

        // returns the assigned view camera, or the main camera.
        private Camera ActiveCamera() => viewCamera != null ? viewCamera : Camera.main;

        // works out the throw direction on the floor plane, then applies the sideways bias.
        private Vector3 FlatDirection(Camera cam)
        {
            Vector3 d;
            if (direction == Toward.AlongReference && directionReference != null) d = directionReference.forward;
            else if (cam != null) d = -cam.transform.forward;          // toward the audience.
            else d = -Vector3.forward;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-4f) d = Vector3.back;               // a camera looking straight down gives no direction, so pick one.
            d.Normalize();
            return Quaternion.AngleAxis(yawDegrees, Vector3.up) * d;
        }

        // returns the centre of all his visible renderers' bounds, or the root position if none.
        private Vector3 CenterOfBody()
        {
            bool any = false;
            Bounds b = new Bounds(root.position, Vector3.zero);
            foreach (Renderer r in renderers)
            {
                if (r == null || !r.enabled) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any ? b.center : root.position;
        }

        // true if any of his renderers is inside the camera's view.
        private bool AnyRendererVisible(Camera cam)
        {
            if (cam == null) return true;                                // can't tell, so the max flight time ends it.
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            foreach (Renderer r in renderers)
                if (r != null && r.enabled && GeometryUtility.TestPlanesAABB(planes, r.bounds)) return true;
            return false;
        }

        // draws the throw arc (without the tumble) in the scene view while selected.
        private void OnDrawGizmosSelected()
        {
            if (root == null) return;
            Camera cam = ActiveCamera();
            Vector3 p = root.position + Vector3.up * 0.5f;
            Vector3 v = FlatDirection(cam) * forwardSpeed + Vector3.up * upSpeed;
            Gizmos.color = Color.cyan;
            const float step = 0.05f;
            for (float t = 0f; t < maxFlightSeconds; t += step)
            {
                Vector3 nv = v + Physics.gravity * gravityScale * step;
                Vector3 np = p + nv * step;
                Gizmos.DrawLine(p, np);
                p = np; v = nv;
            }
        }
    }
}
