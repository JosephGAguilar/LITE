using UnityEngine;

// follows one marker id across the StagePlane using a kinematic rigidbody, so ZoneTrigger objects fire as it moves.
// when the marker is lost it holds its last position, avoiding spurious exit events during brief dropouts.
[RequireComponent(typeof(Rigidbody))]
public class MarkerHitbox : MonoBehaviour
{
    [SerializeField] private int markerId = 1;
    [SerializeField] private MarkerTracker tracker;
    [SerializeField] private StagePlane stage;

    [Tooltip("Smoothing time in seconds. Higher = steadier but laggier. Start around 0.08.")]
    [SerializeField] private float smoothTime = 0.08f;

    public int MarkerId => markerId;

    // true while the marker is currently being detected.
    public bool IsTracked => tracker != null && tracker.IsVisible(markerId);

    private Rigidbody body;
    private Collider hitCollider;
    private Vector3 velocity;
    private bool placed;

    // sets up the kinematic rigidbody, disables the collider until first sighting, and checks references.
    private void Awake()
    {
        body = GetComponent<Rigidbody>();
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        // stay inert until the marker is first seen, so the hitbox doesn't trigger zones from the origin.
        hitCollider = GetComponent<Collider>();
        if (hitCollider != null) hitCollider.enabled = false;

        if (tracker == null || stage == null)
        {
            Debug.LogError("MarkerHitbox: assign both the MarkerTracker and the StagePlane.", this);
            enabled = false;
        }
    }

    // moves the hitbox toward the marker's stage position, smoothed to reduce jitter.
    private void FixedUpdate()
    {
        if (!tracker.TryGetNormalized(markerId, out Vector2 normalized)) return;

        Vector3 target = stage.NormalizedToWorld(normalized);

        if (!placed)
        {
            // on first sighting, jump straight there instead of sliding in from the origin.
            body.position = target;
            transform.position = target;
            velocity = Vector3.zero;
            placed = true;
            if (hitCollider != null) hitCollider.enabled = true;
            return;
        }

        Vector3 next = Vector3.SmoothDamp(body.position, target, ref velocity,
                                          smoothTime, Mathf.Infinity, Time.fixedDeltaTime);
        body.MovePosition(next);
    }
}
