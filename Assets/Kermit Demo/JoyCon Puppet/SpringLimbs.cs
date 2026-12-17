using System;
using System.Collections.Generic;
using UnityEngine;

namespace LITE
{
    // makes limbs dangle and flop while keeping them out of the body. each chain (arm, leg, head) is simulated as
    // world-space point masses that feel gravity, lag behind movement, and spring toward a target pose blended between
    // the modelled a-pose and hanging straight down. simple capsules push limbs out of the body. forces and sizes scale
    // with the puppet, so it behaves the same at any size. runs after JoyConPuppetDriver to react to this frame's move.
    [DefaultExecutionOrder(100)]
    public class SpringLimbs : MonoBehaviour
    {
        // one limb's bones and its tuning.
        [Serializable]
        public class Chain
        {
            public string label = "Arm";
            [Tooltip("Bones from the top of the limb down, each the parent of the next (UpperArm, Forearm, Hand).")]
            public List<Transform> bones = new List<Transform>();
            [Tooltip("Where the LAST bone points. Empty = its first child. Set it for the head (use Head_Top).")]
            public Transform tip;
            [Tooltip("How fast the limb swings back toward its target, in cycles per second. Low = limp rag doll, high = stiff.")]
            [Range(0.3f, 12f)] public float frequencyHz = 2.5f;
            [Tooltip("How quickly swinging dies out (per second). Low = it wobbles for a long time.")]
            [Range(0f, 20f)] public float drag = 4f;
            [Range(0f, 3f)] public float gravityScale = 1f;
            [Tooltip("0 = spring back to the modelled pose (A-pose). 1 = hang straight down. Between = a relaxed in-between.")]
            [Range(0f, 1f)] public float hangBlend = 0f;
            [Tooltip("Tilts the hanging direction away from the body by this many degrees, so arms rest against the torso instead of inside it.")]
            [Range(0f, 45f)] public float hangSpreadDegrees = 8f;
            [Tooltip("Thickness of the limb for collisions, as a fraction of the puppet's pelvis-to-head-top length. 0 = a bare line.")]
            [Range(0f, 0.2f)] public float limbRadius = 0.04f;
            [Tooltip("Farthest the FIRST bone (shoulder, hip) may swing from the modelled pose, in degrees.")]
            [Range(5f, 170f)] public float maxAngle = 100f;
            [Tooltip("Farthest each lower bone (elbow, wrist, knee) may bend relative to the bone above it.")]
            [Range(5f, 170f)] public float childMaxAngle = 70f;
        }

        // a capsule on the body that limbs may not enter: the line from a to b, thickened by radius.
        [Serializable]
        public class BodyShape
        {
            public string label = "Torso";
            public Transform a;
            [Tooltip("The other end. Same bone as A makes a sphere.")]
            public Transform b;
            [Tooltip("As a fraction of the puppet's pelvis-to-head-top length.")]
            [Range(0.01f, 0.5f)] public float radius = 0.2f;
            [Tooltip("Chains (by label) that ignore this shape, e.g. a leg ignores its own thigh.")]
            public List<string> ignoreChains = new List<string>();
        }

        [SerializeField] private List<Chain> chains = new List<Chain>();

        [Header("Body (for collisions and hang direction)")]
        [SerializeField] private bool collisions = true;
        [Tooltip("The hips. Also the centre line 'outward' is measured from.")]
        [SerializeField] private Transform pelvis;
        [Tooltip("Top of the head. With the pelvis this defines the puppet's size.")]
        [SerializeField] private Transform headTop;
        [SerializeField] private List<BodyShape> bodyShapes = new List<BodyShape>();

        [Header("Simulation")]
        [Tooltip("Scales gravity for the whole puppet. 1 = real gravity.")]
        [SerializeField] private float globalGravityScale = 1f;
        [Tooltip("Length of an upper arm on a 1 m puppet. Sets how gravity is scaled with size; leave it unless the droop looks wrong.")]
        [SerializeField] private float referenceBoneLength = 0.15f;
        [Tooltip("Longest single simulation step (seconds). Frames longer than this are split.")]
        [SerializeField] private float maxStep = 1f / 90f;
        [SerializeField] private int maxStepsPerFrame = 6;
        [Tooltip("If the puppet jumps farther than this in one frame (a marker re-acquired), limbs snap instead of whipping.")]
        [SerializeField] private float teleportDistance = 1.0f;
        [Tooltip("Draw the collision shapes in the Scene view (select the puppet).")]
        [SerializeField] private bool drawGizmos = true;

        // the simulation state for one bone.
        private class Bone
        {
            public Transform t;
            public Transform parent;
            public Transform tipT;         // the transform this bone points at (its child in the chain).
            public Quaternion restLocal;
            public Vector3 localDir;       // the direction to the tip, in this bone's own axes.
            public Vector3 tipPos, prevTip;
            public float Length => (tipT.position - t.position).magnitude;   // measured live, so scaling the puppet never leaves it stale.
        }

        private readonly List<List<Bone>> sim = new List<List<Bone>>();
        private bool ready;
        private bool needsInit;
        private Vector3 lastRootPos;

        // fills in kermit's chains and body shapes when the component is first added.
        private void Reset() => AutoFillKermit();

        // sets up chains for kermit's arms, legs and head, plus body shapes for collisions.
        [ContextMenu("Auto-fill Kermit arms, legs, head and body shapes")]
        public void AutoFillKermit()
        {
            chains.Clear();
            // arms and legs dangle (hangBlend 0.85 and 0.9); the head stays put.
            chains.Add(MakeChain("Right arm", 2.5f, 4f, 1.0f, 0.85f, 10f, 0.04f, 100f, "Bip001_R_UpperArm", "Bip001_R_Forearm", "Bip001_R_Hand"));
            chains.Add(MakeChain("Left arm", 2.5f, 4f, 1.0f, 0.85f, 10f, 0.04f, 100f, "Bip001_L_UpperArm", "Bip001_L_Forearm", "Bip001_L_Hand"));
            chains.Add(MakeChain("Right leg", 3f, 4f, 1.0f, 0.9f, 4f, 0.06f, 60f, "Bip001_R_Thigh", "Bip001_R_Calf", "Bip001_R_Foot"));
            chains.Add(MakeChain("Left leg", 3f, 4f, 1.0f, 0.9f, 4f, 0.06f, 60f, "Bip001_L_Thigh", "Bip001_L_Calf", "Bip001_L_Foot"));
            Chain head = MakeChain("Head", 5f, 5f, 0.5f, 0f, 0f, 0f, 35f, "Bip001_Head");
            head.tip = FindDeep(transform, "Bip001_Head_Top");
            chains.Add(head);

            pelvis = FindDeep(transform, "Bip001_Pelvis");
            headTop = FindDeep(transform, "Bip001_Head_Top");

            // radii measured from the fbx mesh (torso and head about 1.0 units, thigh about 0.45) against a
            // pelvis-to-head-top length of about 4.5 units.
            bodyShapes.Clear();
            bodyShapes.Add(Shape("Torso", "Bip001_Pelvis", "Bip001_Neck", 0.22f, "Head", "Right leg", "Left leg"));
            bodyShapes.Add(Shape("Head", "Bip001_Head", "Bip001_Head_Top", 0.22f, "Head", "Right leg", "Left leg"));
            bodyShapes.Add(Shape("Right thigh", "Bip001_R_Thigh", "Bip001_R_Calf", 0.10f, "Head", "Right leg"));
            bodyShapes.Add(Shape("Left thigh", "Bip001_L_Thigh", "Bip001_L_Calf", 0.10f, "Head", "Left leg"));
        }

        // builds a chain from bone names with the given tuning, warning about any bone that isn't found.
        private Chain MakeChain(string label, float hz, float drag, float grav, float hang, float spread, float radius, float maxAng, params string[] boneNames)
        {
            var c = new Chain
            {
                label = label, frequencyHz = hz, drag = drag, gravityScale = grav, hangBlend = hang,
                hangSpreadDegrees = spread, limbRadius = radius, maxAngle = maxAng
            };
            foreach (string n in boneNames)
            {
                Transform b = FindDeep(transform, n);
                if (b != null) c.bones.Add(b);
                else Debug.LogWarning($"SpringLimbs: bone {n} not found under {name}.", this);
            }
            return c;
        }

        // builds a body shape between two named bones, ignored by the listed chains.
        private BodyShape Shape(string label, string a, string b, float radius, params string[] ignore)
        {
            return new BodyShape
            {
                label = label, a = FindDeep(transform, a), b = FindDeep(transform, b), radius = radius,
                ignoreChains = new List<string>(ignore)
            };
        }

        // builds the simulation bones from each chain, recording rest rotations and tip directions.
        private void Start()
        {
            foreach (Chain c in chains)
            {
                var list = new List<Bone>();
                for (int i = 0; i < c.bones.Count; i++)
                {
                    Transform b = c.bones[i];
                    if (b == null) continue;
                    // a bone points at the next bone in the chain, or for the last bone, the chain's tip or first child.
                    Transform tipT = i + 1 < c.bones.Count ? c.bones[i + 1] : (c.tip != null ? c.tip : (b.childCount > 0 ? b.GetChild(0) : null));
                    if (tipT == null) continue;
                    Vector3 toTip = tipT.position - b.position;
                    list.Add(new Bone
                    {
                        t = b,
                        parent = b.parent,
                        tipT = tipT,
                        restLocal = b.localRotation,
                        localDir = b.InverseTransformDirection(toTip.normalized)
                    });
                }
                sim.Add(list);
            }
            lastRootPos = transform.position;
            ready = true;
            needsInit = true;       // tip points are placed on the first LateUpdate, after every Start() (and any size fit) has run.
            if (collisions && (pelvis == null || headTop == null))
            {
                Debug.LogWarning("SpringLimbs: set Pelvis and Head Top (or use the context menu) for collisions and hang direction. Collisions are off.", this);
                collisions = false;
            }
        }

        // steps the simulation in small substeps after the driver has moved the puppet this frame.
        private void LateUpdate()
        {
            if (!ready) return;
            if (needsInit) { needsInit = false; SnapToRest(); }

            bool teleported = (transform.position - lastRootPos).sqrMagnitude > teleportDistance * teleportDistance;
            lastRootPos = transform.position;

            float remaining = Time.deltaTime;
            int steps = 0;
            while (remaining > 1e-5f && steps < maxStepsPerFrame)
            {
                float dt = Mathf.Min(remaining, maxStep);
                remaining -= dt;
                steps++;
                for (int c = 0; c < chains.Count; c++) Step(chains[c], sim[c], dt, teleported && steps == 1);
            }
        }

        // places every bone's tip point at its rest pose with no velocity.
        private void SnapToRest()
        {
            for (int c = 0; c < sim.Count; c++)
            {
                var bones = sim[c];
                for (int i = 0; i < bones.Count; i++)
                {
                    Bone b = bones[i];
                    Quaternion parentRot = i == 0 ? b.parent.rotation : bones[i - 1].t.rotation;
                    Vector3 p = b.t.position + parentRot * b.restLocal * b.localDir * b.Length;
                    b.tipPos = p; b.prevTip = p;
                }
            }
        }

        // advances one chain by dt using verlet integration, then applies collisions and joint limits and aims each bone.
        private void Step(Chain chain, List<Bone> bones, float dt, bool snap)
        {
            if (bones.Count == 0) return;
            // forces are scaled so a limb's swing is a fixed angle at any size: gravity grows with the chain's first bone,
            // and each bone's spring grows as the bone gets shorter (clamped, so tiny bones stay stable).
            float chainLen = Mathf.Max(bones[0].Length, 1e-4f);
            Vector3 g = Physics.gravity * (chain.gravityScale * globalGravityScale * chainLen / referenceBoneLength);
            float w = 2f * Mathf.PI * chain.frequencyHz;
            float keep = Mathf.Exp(-chain.drag * dt);

            bool canCollide = collisions && pelvis != null && headTop != null;
            float refLen = canCollide ? Mathf.Max((headTop.position - pelvis.position).magnitude, 1e-4f) : 1f;
            float limbR = chain.limbRadius * refLen;
            float hang = chain.hangBlend;

            for (int i = 0; i < bones.Count; i++)
            {
                Bone b = bones[i];
                // where this bone would point if the limb held its modelled pose, given where its parent is now.
                Quaternion parentRot = i == 0 ? b.parent.rotation : bones[i - 1].t.rotation;
                Quaternion restRot = parentRot * b.restLocal;
                Vector3 restDir = restRot * b.localDir;
                Vector3 origin = b.t.position;
                float length = Mathf.Max(b.Length, 1e-4f);
                float omega2 = w * w * Mathf.Clamp(chainLen / length, 0.25f, 4f);   // spring pull per unit of displacement.

                // the spring pulls toward the modelled pose, blended toward hanging down.
                Vector3 targetDir = restDir;
                if (hang > 0f)
                {
                    Vector3 hangDir = HangDirection(origin, chain.hangSpreadDegrees, restDir);
                    targetDir = Vector3.Slerp(restDir, hangDir, hang).normalized;
                }
                Vector3 targetTip = origin + targetDir * length;

                if (snap)
                {
                    Vector3 s = origin + restDir * length;
                    b.tipPos = s; b.prevTip = s;
                }

                // verlet step: damped velocity plus gravity and the spring force.
                Vector3 vel = (b.tipPos - b.prevTip) * keep;
                Vector3 accel = g + (targetTip - b.tipPos) * omega2;
                Vector3 candidate = b.tipPos + vel + accel * (dt * dt);
                Vector3 next = candidate;

                // collisions: push the tip out of the body, then re-impose the bone length.
                Vector3 pushNormal = Vector3.zero;
                if (canCollide)
                    pushNormal = Collide(chain, origin, ref next, length, limbR, refLen);

                // joint limit, measured from the modelled pose.
                Vector3 dir = next - origin;
                dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : restDir;
                float limit = i == 0 ? chain.maxAngle : chain.childMaxAngle;
                float ang = Vector3.Angle(restDir, dir);
                if (ang > limit) dir = Vector3.Slerp(restDir, dir, limit / ang).normalized;
                next = origin + dir * length;

                // keep the speed it had, minus any part driving into the body, so it doesn't bounce off the torso.
                Vector3 v = candidate - b.tipPos;
                if (pushNormal != Vector3.zero)
                {
                    float into = Vector3.Dot(v, pushNormal);
                    if (into < 0f) v -= pushNormal * into;
                }
                b.prevTip = next - v;
                b.tipPos = next;

                b.t.rotation = Quaternion.FromToRotation(restDir, dir) * restRot;
            }
        }

        // returns world down, tilted away from the body's centre line (the pelvis) by spreadDegrees.
        private Vector3 HangDirection(Vector3 origin, float spreadDegrees, Vector3 fallbackHorizontalFrom)
        {
            Vector3 down = Vector3.down;
            if (spreadDegrees <= 0f) return down;
            Vector3 outward = pelvis != null ? origin - pelvis.position : fallbackHorizontalFrom;
            outward = Vector3.ProjectOnPlane(outward, Vector3.up);
            if (outward.sqrMagnitude < 1e-8f) outward = Vector3.ProjectOnPlane(fallbackHorizontalFrom, Vector3.up);
            if (outward.sqrMagnitude < 1e-8f) return down;
            float s = spreadDegrees * Mathf.Deg2Rad;
            return (down * Mathf.Cos(s) + outward.normalized * Mathf.Sin(s)).normalized;
        }

        // pushes the limb (origin to tip, thickened by limbR) out of every body capsule.
        // returns the averaged push direction, or zero if nothing touched.
        private Vector3 Collide(Chain chain, Vector3 origin, ref Vector3 tip, float length, float limbR, float refLen)
        {
            Vector3 normalSum = Vector3.zero;
            // two passes, since pushing out of one shape can push into another.
            for (int iter = 0; iter < 2; iter++)
            {
                bool any = false;
                for (int k = 0; k < bodyShapes.Count; k++)
                {
                    BodyShape s = bodyShapes[k];
                    if (s.a == null || s.b == null || s.ignoreChains.Contains(chain.label)) continue;
                    Vector3 a = s.a.position, bb = s.b.position;
                    float r = s.radius * refLen + limbR;

                    ClosestSegmentSegment(origin, tip, a, bb, out float along, out Vector3 pLimb, out Vector3 pBody);
                    Vector3 d = pLimb - pBody;
                    float dist = d.magnitude;
                    if (dist >= r) continue;

                    Vector3 n;
                    if (dist > 1e-5f) n = d / dist;
                    else
                    {
                        Vector3 axis = bb - a;
                        n = Vector3.ProjectOnPlane(pLimb - 0.5f * (a + bb), axis);       // the limb crosses the axis, so push straight out.
                        n = n.sqrMagnitude > 1e-10f ? n.normalized : Vector3.right;
                    }
                    // the contact is 'along' of the way down the limb, so moving the tip by pen/along moves the contact by pen.
                    tip += n * ((r - dist) / Mathf.Max(along, 0.3f));
                    Vector3 dir = tip - origin;
                    tip = origin + dir.normalized * length;
                    normalSum += n;
                    any = true;
                }
                if (!any) break;
            }
            return normalSum.sqrMagnitude > 1e-10f ? normalSum.normalized : Vector3.zero;
        }

        // finds the closest points between segments p1-q1 and p2-q2 (ericson, real-time collision detection 5.1.9).
        // 'along' is how far down the first segment the closest point is, from 0 to 1. handles zero-length segments.
        public static void ClosestSegmentSegment(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out float along, out Vector3 c1, out Vector3 c2)
        {
            Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            const float eps = 1e-9f;
            if (a <= eps && e <= eps) { s = t = 0f; }
            else if (a <= eps) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= eps) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom > eps ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            along = s;
            c1 = p1 + d1 * s;
            c2 = p2 + d2 * t;
        }

        // draws the body collision shapes in the scene view while selected.
        private void OnDrawGizmosSelected()
        {
            if (!drawGizmos || pelvis == null || headTop == null) return;
            float refLen = (headTop.position - pelvis.position).magnitude;
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
            foreach (BodyShape s in bodyShapes)
            {
                if (s.a == null || s.b == null) continue;
                float r = s.radius * refLen;
                Gizmos.DrawWireSphere(s.a.position, r);
                Gizmos.DrawWireSphere(s.b.position, r);
                Gizmos.DrawLine(s.a.position, s.b.position);
            }
        }

        // recursively searches the hierarchy under root for a transform with the given name.
        private static Transform FindDeep(Transform root, string n)
        {
            if (root.name == n) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform f = FindDeep(root.GetChild(i), n);
                if (f != null) return f;
            }
            return null;
        }
    }
}
