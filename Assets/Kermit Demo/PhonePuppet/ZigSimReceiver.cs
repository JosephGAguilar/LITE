using System;
using System.Collections.Generic;
using UnityEngine;
using extOSC;

// the latest readings from one phone, exactly as ZIG SIM sent them.
public struct ZigSimSnapshot
{
    public Vector4 Quaternion;          // x, y, z, w.
    public Vector3 Gyro;                // rad/s, device frame.
    public Vector3 Gravity;             // g, device frame.
    public Vector3 Accel;               // g, device frame.
    public bool HasQuaternion, HasGyro, HasGravity, HasAccel;
    public float SecondsSinceMessage;   // since any message from this phone.
    public int TouchCount;              // goes up by one for each new touch.
    public float SecondsSinceTouch;     // since the last touch message of any kind (large if never touched).
    public float TouchX, TouchY;        // finger 0, as ZIG SIM reports it (touch01 / touch02).
    public float TouchRadius;           // touchradius0; 0 until ZIG SIM sends one.
    public float TouchForce;            // touchforce0; many iPhones always report 0.
}

// receives ZIG SIM's osc stream, addressed /ZIGSIM/<device name>/<sensor> (the older /<id>/<sensor> form also works).
// the device name identifies each phone, so several phones can share one port. in ZIG SIM, use udp + osc, point it at
// this computer and port, and enable quaternion, gravity, acceleration, gyro and touch. thread-safe via a lock.
public class ZigSimReceiver : MonoBehaviour
{
    [SerializeField] private OSCReceiver receiver;

    [Tooltip("Address mask for touch messages. ZIG SIM documents /<id>/touch01 and /touch02 (finger 0 x and y), " +
             "plus touchradius0 and touchforce0; this mask matches all of them.")]
    [SerializeField] private string touchAddressMask = "/ZIGSIM/*/touch*";

    [Tooltip("A touch message arriving after at least this long since the last one counts as a new touch.")]
    [SerializeField] private float touchGapSeconds = 0.15f;

    [SerializeField] private bool logNewDevices = true;

    // raised on the main thread the first time a phone is heard from.
    public event Action<string> DeviceDiscovered;

    // the stored readings for one phone.
    private class Device
    {
        public Vector4 Quaternion; public Vector3 Gyro, Gravity, Accel;
        public bool HasQuaternion, HasGyro, HasGravity, HasAccel;
        public double LastMessage, LastTouchMessage = -1000.0;
        public int TouchCount;
        public float TouchX, TouchY, TouchRadius, TouchForce;
    }

    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly Dictionary<string, Device> devices = new Dictionary<string, Device>();
    private readonly Queue<string> newDevices = new Queue<string>();
    private readonly object gate = new object();

    // checks the receiver is assigned and binds sensor and touch addresses in both address formats.
    private void Start()
    {
        if (receiver == null)
        {
            Debug.LogError("ZigSimReceiver: assign an OSCReceiver.", this);
            enabled = false;
            return;
        }
        foreach (string prefix in new[] { "/ZIGSIM/*", "/*" })
        {
            receiver.Bind(prefix + "/quaternion", m => Store(m, "quaternion"));
            receiver.Bind(prefix + "/gyro", m => Store(m, "gyro"));
            receiver.Bind(prefix + "/gravity", m => Store(m, "gravity"));
            receiver.Bind(prefix + "/accel", m => Store(m, "accel"));
        }
        receiver.Bind(touchAddressMask, OnTouch);
        receiver.Bind("/*/touch*", OnTouch);
    }

    // announces newly discovered phones on the main thread.
    private void Update()
    {
        while (true)
        {
            string id;
            lock (gate)
            {
                if (newDevices.Count == 0) break;
                id = newDevices.Dequeue();
            }
            if (logNewDevices) Debug.Log($"ZIG SIM phone found: {id}");
            DeviceDiscovered?.Invoke(id);
        }
    }

    // splits "/ZIGSIM/<deviceName>/<command>" or the legacy "/<deviceId>/<command>" into id and command.
    private static bool SplitAddress(string address, out string id, out string command)
    {
        id = command = null;
        string[] parts = address.Split('/');
        int i = 1;
        if (parts.Length >= 4 && parts[1] == "ZIGSIM") i = 2;
        if (parts.Length < i + 2) return false;
        id = parts[i];
        command = parts[i + 1];
        return id.Length > 0;
    }

    // returns the stored device for an id, creating and queueing it for announcement if new. call under the lock.
    private Device GetOrAdd(string id)
    {
        if (!devices.TryGetValue(id, out Device d))
        {
            d = new Device();
            devices[id] = d;
            newDevices.Enqueue(id);
        }
        return d;
    }

    // stores a quaternion, gyro, gravity or accel reading for the phone that sent it.
    private void Store(OSCMessage message, string command)
    {
        if (!SplitAddress(message.Address, out string id, out string cmd) || cmd != command) return;
        int need = command == "quaternion" ? 4 : 3;
        if (message.Values.Count < need) return;

        float a = message.Values[0].FloatValue;
        float b = message.Values[1].FloatValue;
        float c = message.Values[2].FloatValue;
        float w = need == 4 ? message.Values[3].FloatValue : 0f;

        lock (gate)
        {
            Device d = GetOrAdd(id);
            switch (command)
            {
                case "quaternion": d.Quaternion = new Vector4(a, b, c, w); d.HasQuaternion = true; break;
                case "gyro":       d.Gyro = new Vector3(a, b, c);          d.HasGyro = true;       break;
                case "gravity":    d.Gravity = new Vector3(a, b, c);       d.HasGravity = true;    break;
                case "accel":      d.Accel = new Vector3(a, b, c);         d.HasAccel = true;      break;
            }
            d.LastMessage = Clock.Elapsed.TotalSeconds;
        }
    }

    // records a touch message, counting it as a new touch if enough time has passed since the last one.
    private void OnTouch(OSCMessage message)
    {
        if (!SplitAddress(message.Address, out string id, out string cmd)) return;
        if (!cmd.StartsWith("touch", StringComparison.Ordinal)) return;

        lock (gate)
        {
            Device d = GetOrAdd(id);
            double now = Clock.Elapsed.TotalSeconds;
            if (now - d.LastTouchMessage > touchGapSeconds) d.TouchCount++;
            d.LastTouchMessage = now;
            d.LastMessage = now;
            if (message.Values.Count > 0)
            {
                float v = message.Values[0].FloatValue;
                switch (cmd)
                {
                    case "touch01": d.TouchX = v; break;
                    case "touch02": d.TouchY = v; break;
                    case "touchradius0": d.TouchRadius = v; break;
                    case "touchforce0": d.TouchForce = v; break;
                }
            }
        }
    }

    // returns the ids of every phone heard from so far.
    public List<string> DeviceIds()
    {
        lock (gate) return new List<string>(devices.Keys);
    }

    // copies the latest readings for one phone. false if that phone hasn't been heard from.
    public bool TryGetSnapshot(string id, out ZigSimSnapshot snapshot)
    {
        lock (gate)
        {
            if (!devices.TryGetValue(id, out Device d))
            {
                snapshot = default;
                return false;
            }
            snapshot = new ZigSimSnapshot
            {
                Quaternion = d.Quaternion, Gyro = d.Gyro, Gravity = d.Gravity, Accel = d.Accel,
                HasQuaternion = d.HasQuaternion, HasGyro = d.HasGyro,
                HasGravity = d.HasGravity, HasAccel = d.HasAccel,
                SecondsSinceMessage = (float)(Clock.Elapsed.TotalSeconds - d.LastMessage),
                TouchCount = d.TouchCount,
                SecondsSinceTouch = (float)(Clock.Elapsed.TotalSeconds - d.LastTouchMessage),
                TouchX = d.TouchX, TouchY = d.TouchY, TouchRadius = d.TouchRadius, TouchForce = d.TouchForce,
            };
            return true;
        }
    }
}
