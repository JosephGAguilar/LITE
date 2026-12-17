using System;
using UnityEngine;
using UnityEngine.Events;

// put this on anything a beam can touch. with shootable off it acts as a light-cue zone;
// with shootable on it acts as a target (e.g. a zombie). the collider can be a trigger or solid.
public class BeamTarget : MonoBehaviour
{
    [SerializeField] private bool shootable;

    public UnityEvent onBeamEnter;
    public UnityEvent onBeamExit;
    public UnityEvent onShot;

    public event Action<AimBeam> BeamEntered;
    public event Action<AimBeam> BeamExited;
    public event Action<AimBeam> Shot;

    public bool Shootable => shootable;
    public int BeamCount { get; private set; }

    // called by a beam when it starts touching this. the unity event only fires for the first beam.
    public void NotifyEnter(AimBeam beam)
    {
        BeamCount++;
        if (BeamCount == 1) onBeamEnter.Invoke();
        BeamEntered?.Invoke(beam);
    }

    // called by a beam when it stops touching this. the unity event only fires when the last beam leaves.
    public void NotifyExit(AimBeam beam)
    {
        BeamCount = Mathf.Max(0, BeamCount - 1);
        if (BeamCount == 0) onBeamExit.Invoke();
        BeamExited?.Invoke(beam);
    }

    // called by a beam when its player fires while this is the nearest shootable target.
    public void NotifyShot(AimBeam beam)
    {
        onShot.Invoke();
        Shot?.Invoke(beam);
    }
}
