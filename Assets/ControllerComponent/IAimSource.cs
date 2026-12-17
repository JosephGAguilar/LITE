using System;
using UnityEngine;

// anything that reports where a player is pointing and when they fire. AimBeam only uses this
// interface, so swapping the controller (phone, Joy-Con, etc.) never touches the beam.
public interface IAimSource
{
    // the aim direction as a world-space unit vector.
    Vector3 Direction { get; }

    // false until data arrives, and while the data is stale.
    bool HasSignal { get; }

    // raised on the main thread each time the player pulls the trigger.
    event Action Fired;
}
