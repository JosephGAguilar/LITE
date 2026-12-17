using System.Collections.Generic;
using UnityEngine;
using extOSC;

// listens for osc messages from detect_markers.py or fake_sender.py and stores the latest data per marker:
// /marker/{id} [x, y] is a normalized position (0,0 is top-left, y down), and /marker/{id}/lost means it vanished.
// other scripts read from this, so network rate and frame rate stay decoupled.
public class MarkerTracker : MonoBehaviour
{
    [SerializeField] private OSCReceiver receiver;

    [Tooltip("Treat a marker as not visible if no position arrives for this long. " +
             "Backs up the /lost message in case a packet is dropped or the Python script dies.")]
    [SerializeField] private float timeoutSeconds = 0.5f;

    // raised on the main thread when a marker appears or reappears.
    public event System.Action<int> MarkerFound;

    // raised on the main thread when a marker disappears.
    public event System.Action<int> MarkerLost;

    // the latest known data for one marker.
    private class State
    {
        public Vector2 Position;
        public double LastSeen;
        public bool LostFlag;
        public bool Visible;
    }

    // a stopwatch is safe to read from any thread, unlike some UnityEngine.Time members.
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    private readonly Dictionary<int, State> states = new Dictionary<int, State>();
    private readonly object gate = new object();
    private readonly List<int> foundBuffer = new List<int>();
    private readonly List<int> lostBuffer = new List<int>();

    // checks the receiver is assigned and binds the osc address handlers.
    private void Start()
    {
        if (receiver == null)
        {
            Debug.LogError("MarkerTracker: assign an OSCReceiver in the Inspector.", this);
            enabled = false;
            return;
        }

        receiver.Bind("/marker/*", OnPosition);
        receiver.Bind("/marker/*/lost", OnLost);
    }

    // stores a marker's new position and the time it was seen. may run off the main thread.
    private void OnPosition(OSCMessage message)
    {
        // expects /marker/3, which splits into ["", "marker", "3"].
        // the length check also ignores /marker/3/lost if the wildcard happens to match it.
        string[] parts = message.Address.Split('/');
        if (parts.Length != 3 || !int.TryParse(parts[2], out int id)) return;
        if (message.Values.Count < 2) return;

        var position = new Vector2(message.Values[0].FloatValue, message.Values[1].FloatValue);

        lock (gate)
        {
            if (!states.TryGetValue(id, out State s))
            {
                s = new State();
                states[id] = s;
            }
            s.Position = position;
            s.LastSeen = Clock.Elapsed.TotalSeconds;
            s.LostFlag = false;
        }
    }

    // flags a marker as lost. may run off the main thread.
    private void OnLost(OSCMessage message)
    {
        // expects /marker/3/lost, which splits into ["", "marker", "3", "lost"].
        string[] parts = message.Address.Split('/');
        if (parts.Length != 4 || parts[3] != "lost" || !int.TryParse(parts[2], out int id)) return;

        lock (gate)
        {
            if (states.TryGetValue(id, out State s)) s.LostFlag = true;
        }
    }

    // works out which markers became visible or lost since last frame and raises events for them.
    private void Update()
    {
        double now = Clock.Elapsed.TotalSeconds;
        foundBuffer.Clear();
        lostBuffer.Clear();

        // collect changes under the lock, then raise events outside it so handlers can't deadlock.
        lock (gate)
        {
            foreach (var pair in states)
            {
                State s = pair.Value;
                bool visible = !s.LostFlag && (now - s.LastSeen) < timeoutSeconds;

                if (visible && !s.Visible) foundBuffer.Add(pair.Key);
                else if (!visible && s.Visible) lostBuffer.Add(pair.Key);

                s.Visible = visible;
            }
        }

        foreach (int id in foundBuffer) MarkerFound?.Invoke(id);
        foreach (int id in lostBuffer) MarkerLost?.Invoke(id);
    }

    // gets the last known normalized position. still true after a marker is lost; false only if never seen.
    public bool TryGetNormalized(int markerId, out Vector2 position)
    {
        lock (gate)
        {
            if (states.TryGetValue(markerId, out State s))
            {
                position = s.Position;
                return true;
            }
        }
        position = Vector2.zero;
        return false;
    }

    // true while the marker is currently being detected.
    public bool IsVisible(int markerId)
    {
        lock (gate)
        {
            return states.TryGetValue(markerId, out State s) && s.Visible;
        }
    }
}
