using UnityEngine;
using UnityEngine.Events;

// a minimal zombie. wire a shootable BeamTarget's on shot event to TakeHit.
// on death its colliders switch off and it is destroyed after a short delay.
public class Zombie : MonoBehaviour
{
    [SerializeField] private int health = 1;
    [SerializeField] private float destroyDelay = 0.5f;

    public UnityEvent onHit;
    public UnityEvent onKilled;

    public bool IsDead { get; private set; }

    // removes one point of health and kills the zombie when it reaches zero.
    public void TakeHit()
    {
        if (IsDead) return;
        health--;
        onHit.Invoke();
        if (health <= 0) Kill();
    }

    // disables all colliders so beams stop seeing it, fires on killed, and schedules destruction.
    public void Kill()
    {
        if (IsDead) return;
        IsDead = true;
        foreach (Collider c in GetComponentsInChildren<Collider>()) c.enabled = false;
        onKilled.Invoke();
        Destroy(gameObject, destroyDelay);
    }
}
