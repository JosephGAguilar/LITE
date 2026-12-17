using UnityEngine;

namespace LITE
{
    // makes a prop spin and bob like a videogame pickup. put it on the model, under a still parent
    // that holds the Edible script and collider, so the motion never moves the collider.
    public class PickupSpin : MonoBehaviour
    {
        [Header("Spin")]
        [Tooltip("Degrees per second about the up axis. Negative spins the other way. 0 = no spin.")]
        [SerializeField] private float spinDegreesPerSecond = 90f;
        [Tooltip("Lean the spin axis over a little, so the apple shows more of itself as it turns. 0 = upright.")]
        [Range(0f, 45f)] [SerializeField] private float tiltDegrees = 12f;

        [Header("Bob")]
        [Tooltip("How far it rises and falls from where you placed it, in world units. 0 = no bob.")]
        [SerializeField] private float bobHeight = 0.08f;
        [Tooltip("Bobs per second. 0.5 to 1 feels like a classic pickup.")]
        [SerializeField] private float bobsPerSecond = 0.7f;

        [Header("Variety")]
        [Tooltip("Start each pickup at a random point in its bob and spin, so a row of them doesn't move in lockstep.")]
        [SerializeField] private bool randomStart = true;

        private Vector3 baseLocalPosition;
        private Quaternion baseLocalRotation;
        private float phase;

        // records the resting pose and picks a starting phase.
        private void OnEnable()
        {
            baseLocalPosition = transform.localPosition;
            baseLocalRotation = transform.localRotation;
            phase = randomStart ? Random.value : 0f;
        }

        // restores the resting pose.
        private void OnDisable()
        {
            transform.localPosition = baseLocalPosition;
            transform.localRotation = baseLocalRotation;
        }

        // applies the tilted spin and the sine-wave bob each frame.
        private void Update()
        {
            float t = Time.time;

            float spin = (spinDegreesPerSecond * t + phase * 360f) % 360f;
            transform.localRotation = baseLocalRotation
                                    * Quaternion.AngleAxis(tiltDegrees, Vector3.right)
                                    * Quaternion.AngleAxis(spin, Vector3.up);

            float bob = Mathf.Sin((t * bobsPerSecond + phase) * 2f * Mathf.PI) * bobHeight;
            transform.localPosition = baseLocalPosition + Vector3.up * bob;
        }
    }
}
