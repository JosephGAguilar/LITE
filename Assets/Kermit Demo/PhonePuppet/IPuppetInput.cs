using System;
using UnityEngine;

namespace LITE
{
    // what the puppet driver needs from any hand controller (Joy-Con, ZIG SIM phone, etc.).
    // JoyConPuppetDriver only uses this interface, so changing controllers never touches the puppet.
    public interface IPuppetInput
    {
        // false until data arrives, and while it is stale.
        bool HasSignal { get; }

        // controller orientation in a y-up world. the driver only uses its change since the last recenter.
        Quaternion Orientation { get; }

        // true once vertical acceleration can be trusted.
        bool GravityKnown { get; }

        // up/down hand acceleration in g with gravity removed. positive means accelerating upward.
        float VerticalAccelG { get; }

        // the same quantity without relying on orientation. controllers without it return VerticalAccelG.
        float VerticalAccelDeviceHighPassG { get; }

        // true while the mouth should be open.
        bool MouthHeld { get; }

        // raised when the performer marks the current pose as neutral.
        event Action Recentered;

        // makes the current pose neutral. callable from a gm console button.
        void Recenter();

        // a short haptic buzz. controllers without haptics ignore it.
        void Pulse(float seconds, float strength);
    }
}
