using System.Collections.Generic;
using UnityEngine;

// an invisible beam along a player's aim. every BeamTarget it passes through gets enter/exit events,
// and firing shoots the nearest shootable target, ignoring light-cue zones in front of it.
// the beam starts at the origin transform raised by originHeight; aim comes from any IAimSource.
public class AimBeam : MonoBehaviour
{
    [Tooltip("A component that implements IAimSource, e.g. PhoneAimSource.")]
    [SerializeField] private MonoBehaviour aimSource;
    [Tooltip("Where the beam starts, e.g. the player's MarkerHitbox. Empty = this object.")]
    [SerializeField] private Transform origin;
    [Tooltip("Raise the start of the beam to about gun height.")]
    [SerializeField] private float originHeight = 1.4f;
    [SerializeField] private float maxDistance = 40f;
    [Tooltip("0 = a thin ray. A little more (0.1 to 0.3) is a forgiving aim assist.")]
    [SerializeField] private float radius = 0f;
    [SerializeField] private LayerMask hitMask = ~0;
    [Tooltip("Optional visible line for rehearsal. Put it on your DebugOverlay layer so the audience camera skips it.")]
    [SerializeField] private LineRenderer debugLine;
    [SerializeField] private string playerName = "Player";

    public string PlayerName => playerName;

    private IAimSource source;
    private readonly RaycastHit[] buffer = new RaycastHit[32];
    private readonly HashSet<BeamTarget> current = new HashSet<BeamTarget>();
    private readonly HashSet<BeamTarget> next = new HashSet<BeamTarget>();
    private readonly List<BeamTarget> changed = new List<BeamTarget>();
    private BeamTarget nearestShootable;

    // resolves the aim source and disables the beam if it isn't an IAimSource.
    private void Awake()
    {
        source = aimSource as IAimSource;
        if (source == null)
        {
            Debug.LogError("AimBeam: the Aim Source must be a component that implements IAimSource.", this);
            enabled = false;
        }
    }

    // listens for the trigger.
    private void OnEnable()
    {
        if (source != null) source.Fired += OnFired;
    }

    // stops listening and releases every target, so no light cue is left stuck on.
    private void OnDisable()
    {
        if (source != null) source.Fired -= OnFired;
        next.Clear();
        ApplyChanges();
        if (debugLine != null) debugLine.enabled = false;
    }

    // casts the beam, collects every target it touches, and finds the nearest shootable one.
    private void Update()
    {
        next.Clear();
        nearestShootable = null;
        float nearestDistance = float.MaxValue;
        float lineLength = maxDistance;
        Vector3 start = (origin != null ? origin.position : transform.position) + Vector3.up * originHeight;
        Vector3 direction = source.Direction;

        if (source.HasSignal)
        {
            // a sphere cast when radius is set (aim assist), otherwise a plain ray. both include triggers.
            int count = radius > 0f
                ? Physics.SphereCastNonAlloc(start, radius, direction, buffer, maxDistance, hitMask, QueryTriggerInteraction.Collide)
                : Physics.RaycastNonAlloc(start, direction, buffer, maxDistance, hitMask, QueryTriggerInteraction.Collide);

            for (int i = 0; i < count; i++)
            {
                BeamTarget target = buffer[i].collider.GetComponentInParent<BeamTarget>();
                if (target == null) continue;
                next.Add(target);
                if (target.Shootable && buffer[i].distance < nearestDistance)
                {
                    nearestDistance = buffer[i].distance;
                    nearestShootable = target;
                }
            }
            // the debug line stops at the target that would be shot.
            if (nearestShootable != null) lineLength = nearestDistance;
        }

        ApplyChanges();

        if (debugLine != null)
        {
            debugLine.enabled = source.HasSignal;
            debugLine.positionCount = 2;
            debugLine.SetPosition(0, start);
            debugLine.SetPosition(1, start + direction * lineLength);
        }
    }

    // compares this frame's targets (next) with last frame's (current), fires exit and enter, then swaps.
    private void ApplyChanges()
    {
        changed.Clear();
        foreach (BeamTarget t in current) if (!next.Contains(t)) changed.Add(t);
        foreach (BeamTarget t in changed) if (t != null) t.NotifyExit(this);

        changed.Clear();
        foreach (BeamTarget t in next) if (!current.Contains(t)) changed.Add(t);
        foreach (BeamTarget t in changed) t.NotifyEnter(this);

        current.Clear();
        foreach (BeamTarget t in next) current.Add(t);
    }

    // shoots the nearest shootable target under the beam, if any.
    private void OnFired()
    {
        if (nearestShootable != null) nearestShootable.NotifyShot(this);
    }
}
