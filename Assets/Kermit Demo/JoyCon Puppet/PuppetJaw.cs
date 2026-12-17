using UnityEngine;

namespace LITE
{
    // opens and closes kermit's mouth by rotating the Bip001_Jaw bone, which carries the lower lip bones.
    // on start it works out which rotation direction opens the mouth, since that depends on the import.
    [DefaultExecutionOrder(50)]
    public class PuppetJaw : MonoBehaviour
    {
        [Header("Bones (Kermit: names are filled in by the context menu)")]
        [SerializeField] private Transform head;
        [SerializeField] private Transform headTop;
        [SerializeField] private Transform mouthTopCenter;
        [SerializeField] private Transform jaw;
        [SerializeField] private Transform lowerLipCenter;

        [Header("Motion")]
        [Tooltip("Jaw angle when fully open. Kermit's mouth is wide, so 20 to 30 degrees reads well from the audience.")]
        [SerializeField, Range(0f, 60f)] private float maxOpenDegrees = 28f;
        [Tooltip("Seconds to open and to close. Kermit chatter is fast: keep these small.")]
        [SerializeField] private float openTime = 0.05f;
        [SerializeField] private float closeTime = 0.06f;
        [Tooltip("Flip if the mouth opens upward (the automatic sign check got it backwards).")]
        [SerializeField] private bool flipDirection;

        // 0 is closed and 1 is fully open. the driver writes this, but anything else can too.
        public float Open01 { get => target; set => target = Mathf.Clamp01(value); }
        public float Current01 => current;

        private float target, current, velocity;
        private Quaternion restLocal;
        private Vector3 hingeLocal = Vector3.right;
        private float sign = 1f;
        private bool ready;

        // fills in the bone references when the component is first added.
        private void Reset() => AutoFindKermitBones();

        // finds kermit's head and mouth bones by name anywhere under this object.
        [ContextMenu("Auto-find Kermit bones by name")]
        public void AutoFindKermitBones()
        {
            head = FindDeep(transform, "Bip001_Head");
            headTop = FindDeep(transform, "Bip001_Head_Top");
            mouthTopCenter = FindDeep(transform, "Bip001_Mouth_Top_Center");
            jaw = FindDeep(transform, "Bip001_Jaw");
            lowerLipCenter = FindDeep(transform, "Bip001_Mouth_Bottom_Center");
        }

        // checks the bones are assigned, records the jaw's rest pose, and calibrates the hinge.
        private void Start()
        {
            if (jaw == null || head == null || headTop == null || mouthTopCenter == null)
            {
                Debug.LogError("PuppetJaw: assign Head, Head Top, Mouth Top Center and Jaw (use the context menu to auto-find them).", this);
                enabled = false;
                return;
            }
            restLocal = jaw.localRotation;
            CalibrateHinge();
            ready = true;
        }

        // works out the hinge axis and which rotation sign opens the mouth.
        [ContextMenu("Re-calibrate hinge")]
        public void CalibrateHinge()
        {
            // build the head's up and forward directions from bone positions, then take the side-to-side axis.
            Vector3 up = (headTop.position - head.position).normalized;
            Vector3 fwd = mouthTopCenter.position - head.position;
            fwd = (fwd - up * Vector3.Dot(fwd, up)).normalized;
            Vector3 hingeWorld = Vector3.Cross(up, fwd).normalized;
            hingeLocal = jaw.InverseTransformDirection(hingeWorld);

            // probe by rotating 10 degrees about the hinge and checking whether the lower lip moves down.
            Transform lip = lowerLipCenter != null ? lowerLipCenter : jaw;
            Vector3 before = lip.position;
            Quaternion saved = jaw.localRotation;
            jaw.localRotation = saved * Quaternion.AngleAxis(10f, hingeLocal);
            Vector3 moved = lip.position - before;
            jaw.localRotation = saved;
            sign = Vector3.Dot(moved, up) < 0f ? 1f : -1f;
        }

        // eases the jaw toward the target openness after animation has run.
        private void LateUpdate()
        {
            if (!ready) return;
            float time = target > current ? openTime : closeTime;
            current = Mathf.SmoothDamp(current, target, ref velocity, Mathf.Max(0.001f, time));
            float angle = current * maxOpenDegrees * sign * (flipDirection ? -1f : 1f);
            jaw.localRotation = restLocal * Quaternion.AngleAxis(angle, hingeLocal);
        }

        // opens the mouth fully, for checking by eye.
        [ContextMenu("Test: open fully")]
        private void TestOpen() => Open01 = 1f;

        // closes the mouth, for checking by eye.
        [ContextMenu("Test: close")]
        private void TestClose() => Open01 = 0f;

        // recursively searches the hierarchy under root for a transform with the given name.
        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
