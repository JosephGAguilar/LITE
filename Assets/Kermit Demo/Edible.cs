using System.Collections;
using UnityEngine;
using UnityEngine.Events;

namespace LITE
{
    // put this on a prop (e.g. the apple) with a trigger collider. when the puppet's hitbox overlaps it, a crunch
    // plays and it disappears. it is hidden rather than deleted, so Restore() can bring it back between shows.
    [RequireComponent(typeof(Collider))]
    public class Edible : MonoBehaviour
    {
        [Header("Who can eat it")]
        [Tooltip("Only this marker ID can eat it. -1 = any marker.")]
        [SerializeField] private int onlyMarkerId = -1;
        [Tooltip("Only eat while his mouth is open. If he's overlapping with the mouth shut, the apple waits until he opens it.")]
        [SerializeField] private bool requireMouthOpen = false;
        [Range(0.05f, 1f)] [SerializeField] private float mouthOpenThreshold = 0.35f;

        [Header("The crunch")]
        [SerializeField] private AudioClip crunch;
        [Range(0f, 1f)] [SerializeField] private float volume = 1f;
        [Tooltip("Tiny random pitch change so repeated crunches don't sound identical.")]
        [Range(0f, 0.3f)] [SerializeField] private float pitchVariation = 0.05f;

        [Header("Disappearing")]
        [Tooltip("Seconds the apple takes to shrink away. 0 = vanishes instantly.")]
        [SerializeField] private float shrinkSeconds = 0.1f;
        [Tooltip("Delete the apple after eating instead of just hiding it. Then Restore() can't bring it back.")]
        [SerializeField] private bool destroyWhenEaten = false;

        [Header("Hook anything else up here")]
        [Tooltip("Fires once when eaten: start a QLab cue, add a point, play a chew animation, spawn a core.")]
        public UnityEvent onEaten;

        public bool IsEaten { get; private set; }

        private Collider[] colliders;
        private Renderer[] renderers;
        private Vector3 startScale;
        private Coroutine running;

        // makes the collider a trigger when the component is first added.
        private void Reset() => GetComponent<Collider>().isTrigger = true;

        // caches colliders, renderers and the starting scale.
        private void Awake()
        {
            colliders = GetComponentsInChildren<Collider>();
            renderers = GetComponentsInChildren<Renderer>();
            startScale = transform.localScale;
        }

        // tries to be eaten when something enters the trigger.
        private void OnTriggerEnter(Collider other) => TryEat(other);

        // covers the case where the mouth was shut on arrival and opened afterward.
        private void OnTriggerStay(Collider other) { if (requireMouthOpen) TryEat(other); }

        // eats the prop if the overlapping object is an allowed hitbox and, if required, its mouth is open.
        private void TryEat(Collider other)
        {
            if (IsEaten) return;
            MarkerHitbox hitbox = other.GetComponentInParent<MarkerHitbox>();
            if (hitbox == null) return;
            if (onlyMarkerId >= 0 && hitbox.MarkerId != onlyMarkerId) return;

            if (requireMouthOpen)
            {
                PuppetJaw jaw = hitbox.GetComponentInChildren<PuppetJaw>();
                if (jaw != null && jaw.Current01 < mouthOpenThreshold) return;
            }
            Eat();
        }

        // eats it now, whatever is touching it. also callable from a button or a cue.
        public void Eat()
        {
            if (IsEaten) return;
            IsEaten = true;

            PlayCrunch();
            foreach (Collider c in colliders) c.enabled = false;      // so it can't be eaten twice or trigger anything else.
            onEaten.Invoke();
            running = StartCoroutine(Vanish());
        }

        // puts the prop back, ready to be eaten again.
        public void Restore()
        {
            if (!IsEaten) return;
            if (running != null) StopCoroutine(running);
            transform.localScale = startScale;
            foreach (Renderer r in renderers) r.enabled = true;
            foreach (Collider c in colliders) c.enabled = true;
            IsEaten = false;
        }

        // shrinks the prop away, then hides it (or deletes it if destroyWhenEaten is set).
        private IEnumerator Vanish()
        {
            if (shrinkSeconds > 0f)
            {
                // squaring the remaining fraction makes the shrink speed up toward the end.
                for (float t = 0f; t < shrinkSeconds; t += Time.deltaTime)
                {
                    float k = 1f - t / shrinkSeconds;
                    transform.localScale = startScale * (k * k);
                    yield return null;
                }
            }
            foreach (Renderer r in renderers) r.enabled = false;
            transform.localScale = startScale;
            if (destroyWhenEaten) Destroy(gameObject);
            running = null;
        }

        // plays the crunch on a throwaway object, so the sound finishes even if the prop is hidden or deleted.
        private void PlayCrunch()
        {
            if (crunch == null) return;
            var go = new GameObject("Crunch");
            var src = go.AddComponent<AudioSource>();
            src.spatialBlend = 0f;                                      // plain stereo, so it sounds the same wherever the prop is.
            src.pitch = 1f + Random.Range(-pitchVariation, pitchVariation);
            src.PlayOneShot(crunch, volume);
            Destroy(go, crunch.length / Mathf.Max(src.pitch, 0.1f) + 0.2f);
        }
    }
}
