using UnityEngine;
using UnityEngine.Events;

// a trigger region of the stage that raises unity events when a MarkerHitbox enters or leaves it.
// to fire a lighting cue, wire on enter to the same method a gm console button calls.
[RequireComponent(typeof(Collider))]
public class ZoneTrigger : MonoBehaviour
{
    [SerializeField] private string zoneId = "zone";

    [Tooltip("Only react to this marker ID. -1 means any marker.")]
    [SerializeField] private int onlyMarkerId = -1;

    public UnityEvent onEnter;
    public UnityEvent onExit;

    // runs when the component is first added in the editor and makes the collider a trigger.
    private void Reset()
    {
        GetComponent<Collider>().isTrigger = true;
    }

    // fires on enter when a matching hitbox enters the zone.
    private void OnTriggerEnter(Collider other)
    {
        MarkerHitbox hitbox = Match(other);
        if (hitbox == null) return;

        Debug.Log($"[{zoneId}] entered by marker {hitbox.MarkerId}");
        onEnter.Invoke();
    }

    // fires on exit when a matching hitbox leaves the zone.
    private void OnTriggerExit(Collider other)
    {
        MarkerHitbox hitbox = Match(other);
        if (hitbox == null) return;

        Debug.Log($"[{zoneId}] left by marker {hitbox.MarkerId}");
        onExit.Invoke();
    }

    // returns the collider's hitbox if it passes the marker id filter, otherwise null.
    private MarkerHitbox Match(Collider other)
    {
        MarkerHitbox hitbox = other.GetComponentInParent<MarkerHitbox>();
        if (hitbox == null) return null;
        if (onlyMarkerId >= 0 && hitbox.MarkerId != onlyMarkerId) return null;
        return hitbox;
    }
}
