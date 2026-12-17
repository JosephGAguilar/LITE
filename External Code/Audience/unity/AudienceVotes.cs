using System;
using System.Collections.Generic;
using UnityEngine;
using extOSC;

/// <summary>The outcome of one vote, as decided by the relay.</summary>
public struct VoteResult
{
    /// <summary>Winning option, numbered from 0, or -1 if nobody voted.</summary>
    public int WinnerIndex;
    public string WinnerLabel;
    public int TotalVotes;
    public bool WasTie;
    /// <summary>True when the game master called the vote with ForceVote() instead of the count deciding.</summary>
    public bool WasForced;
}

/// <summary>
/// Unity's side of the audience module. The relay server (audience-relay/server.js) is the source
/// of truth; this script mirrors its state over OSC and lets the show open and close votes.
///
///   Unity -> relay (UDP 9001):  /vote/open  prompt seconds option...   /vote/close   /vote/cancel
///                               /vote/force optionIndex
///   relay -> Unity (UDP 9000):  /vote/opened voteId prompt seconds option...
///                               /vote/tally count...   /vote/result winnerIndex label total tie forced
///                               /vote/cancelled   /audience/count n
///
/// All events are raised on the main thread, so handlers can safely touch the UI.
/// Setup: add an OSCReceiver (Local Port = the relay's UNITY_PORT, default 9000; the receiver the
/// marker tracker uses works fine) and an OSCTransmitter (Remote Host = the relay's computer,
/// Remote Port = 9001), then drag both into the slots below.
/// </summary>
public class AudienceVotes : MonoBehaviour
{
    [SerializeField] private OSCReceiver receiver;
    [SerializeField] private OSCTransmitter transmitter;

    // ---- State (read these from UI scripts) ----
    public bool IsOpen { get; private set; }
    public string Prompt { get; private set; } = "";
    public IReadOnlyList<string> Options => options;
    public IReadOnlyList<int> Tally => tally;
    public int AudienceCount { get; private set; }
    public VoteResult? LastResult { get; private set; }

    /// <summary>Seconds left on a timed vote, or -1 if the vote has no time limit or is not open.</summary>
    public float SecondsLeft => (IsOpen && endTime > 0f) ? Mathf.Max(0f, endTime - Time.time) : -1f;

    // ---- Events (main thread) ----
    public event Action Opened;
    public event Action TallyChanged;
    public event Action<VoteResult> Closed;
    public event Action Cancelled;
    public event Action AudienceCountChanged;

    private List<string> options = new List<string>();
    private List<int> tally = new List<int>();
    private float endTime;

    // OSC callbacks may arrive off the main thread. They only parse the message and queue work;
    // Update() runs the queued work on the main thread.
    private readonly Queue<Action> pending = new Queue<Action>();
    private readonly object gate = new object();

    private void Enqueue(Action work)
    {
        lock (gate) pending.Enqueue(work);
    }

    private void Start()
    {
        if (receiver == null || transmitter == null)
        {
            Debug.LogError("AudienceVotes: assign the OSCReceiver and OSCTransmitter.", this);
            enabled = false;
            return;
        }
        receiver.Bind("/vote/opened", OnOpened);
        receiver.Bind("/vote/tally", OnTally);
        receiver.Bind("/vote/result", OnResult);
        receiver.Bind("/vote/cancelled", OnCancelled);
        receiver.Bind("/audience/count", OnCount);
    }

    private void Update()
    {
        while (true)
        {
            Action work;
            lock (gate)
            {
                if (pending.Count == 0) break;
                work = pending.Dequeue();
            }
            work();
        }
    }

    // ------------------------------------------------------------------ commands to the relay

    /// <summary>Open a vote on every phone. seconds = 0 means it stays open until CloseVote().</summary>
    public void OpenVote(string prompt, string[] voteOptions, int seconds = 0)
    {
        var message = new OSCMessage("/vote/open");
        message.AddValue(OSCValue.String(prompt));
        message.AddValue(OSCValue.Int(seconds));
        foreach (string option in voteOptions) message.AddValue(OSCValue.String(option));
        transmitter.Send(message);
    }

    /// <summary>Close the vote now and get the result. Same call a GM console button makes.</summary>
    public void CloseVote() => transmitter.Send(new OSCMessage("/vote/close"));

    /// <summary>
    /// Close the vote and call it for one option (numbered from 0), whatever the count says.
    /// The phones see that option win; the real counts are unaffected.
    /// </summary>
    public void ForceVote(int optionIndex)
    {
        if (!IsOpen) return;
        if (optionIndex < 0 || optionIndex >= options.Count)
        {
            Debug.LogWarning($"AudienceVotes.ForceVote: no option {optionIndex}.", this);
            return;
        }
        var message = new OSCMessage("/vote/force");
        message.AddValue(OSCValue.Int(optionIndex));
        transmitter.Send(message);
    }

    /// <summary>Abandon the vote without a result.</summary>
    public void CancelVote() => transmitter.Send(new OSCMessage("/vote/cancel"));

    // ------------------------------------------------------------------ messages from the relay

    private void OnOpened(OSCMessage message)
    {
        // voteId, prompt, seconds, option...
        if (message.Values.Count < 5) return;
        string prompt = message.Values[1].StringValue;
        int seconds = message.Values[2].IntValue;
        var newOptions = new List<string>();
        for (int i = 3; i < message.Values.Count; i++) newOptions.Add(message.Values[i].StringValue);

        Enqueue(() =>
        {
            IsOpen = true;
            Prompt = prompt;
            options = newOptions;
            tally = new List<int>(new int[newOptions.Count]);
            LastResult = null;
            endTime = seconds > 0 ? Time.time + seconds : 0f;
            Opened?.Invoke();
            TallyChanged?.Invoke();
        });
    }

    private void OnTally(OSCMessage message)
    {
        var counts = new List<int>();
        for (int i = 0; i < message.Values.Count; i++) counts.Add(message.Values[i].IntValue);

        Enqueue(() =>
        {
            tally = counts;
            TallyChanged?.Invoke();
        });
    }

    private void OnResult(OSCMessage message)
    {
        // winnerIndex, winnerLabel, totalVotes, tie, forced (the last is absent from older relays)
        if (message.Values.Count < 4) return;
        var result = new VoteResult
        {
            WinnerIndex = message.Values[0].IntValue,
            WinnerLabel = message.Values[1].StringValue,
            TotalVotes = message.Values[2].IntValue,
            WasTie = message.Values[3].IntValue != 0,
            WasForced = message.Values.Count > 4 && message.Values[4].IntValue != 0,
        };

        Enqueue(() =>
        {
            IsOpen = false;
            LastResult = result;
            Closed?.Invoke(result);
        });
    }

    private void OnCancelled(OSCMessage message)
    {
        Enqueue(() =>
        {
            IsOpen = false;
            LastResult = null;
            Cancelled?.Invoke();
        });
    }

    private void OnCount(OSCMessage message)
    {
        if (message.Values.Count < 1) return;
        int count = message.Values[0].IntValue;

        Enqueue(() =>
        {
            AudienceCount = count;
            AudienceCountChanged?.Invoke();
        });
    }
}
