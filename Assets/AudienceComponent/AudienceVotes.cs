using System;
using System.Collections.Generic;
using UnityEngine;
using extOSC;

// the outcome of one vote, as decided by the relay.
public struct VoteResult
{
    // the winning option, numbered from 0, or -1 if nobody voted.
    public int WinnerIndex;
    public string WinnerLabel;
    public int TotalVotes;
    public bool WasTie;
    // true when the gm called the vote with ForceVote() instead of the count deciding.
    public bool WasForced;
}

// unity's side of the audience module. the relay server (audience-relay/server.js) is the source of truth;
// this mirrors its state over osc and lets the show open and close votes. all events fire on the main thread.
//   unity -> relay (udp 9001): /vote/open prompt seconds option...  /vote/close  /vote/cancel  /vote/force optionIndex
//   relay -> unity (udp 9000): /vote/opened voteId prompt seconds option...  /vote/tally count...
//                              /vote/result winnerIndex label total tie forced  /vote/cancelled  /audience/count n
public class AudienceVotes : MonoBehaviour
{
    [SerializeField] private OSCReceiver receiver;
    [SerializeField] private OSCTransmitter transmitter;

    // state for ui scripts to read.
    public bool IsOpen { get; private set; }
    public string Prompt { get; private set; } = "";
    public IReadOnlyList<string> Options => options;
    public IReadOnlyList<int> Tally => tally;
    public int AudienceCount { get; private set; }
    public VoteResult? LastResult { get; private set; }

    // seconds left on a timed vote, or -1 if the vote is untimed or not open.
    public float SecondsLeft => (IsOpen && endTime > 0f) ? Mathf.Max(0f, endTime - Time.time) : -1f;

    // events, all raised on the main thread.
    public event Action Opened;
    public event Action TallyChanged;
    public event Action<VoteResult> Closed;
    public event Action Cancelled;
    public event Action AudienceCountChanged;

    private List<string> options = new List<string>();
    private List<int> tally = new List<int>();
    private float endTime;

    // osc callbacks may arrive off the main thread, so they only parse and queue work for Update() to run.
    private readonly Queue<Action> pending = new Queue<Action>();
    private readonly object gate = new object();

    // queues work to run on the main thread.
    private void Enqueue(Action work)
    {
        lock (gate) pending.Enqueue(work);
    }

    // checks the osc components are assigned and binds the relay's messages.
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

    // runs all queued work on the main thread.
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

    // opens a vote on every phone. seconds = 0 keeps it open until CloseVote().
    public void OpenVote(string prompt, string[] voteOptions, int seconds = 0)
    {
        var message = new OSCMessage("/vote/open");
        message.AddValue(OSCValue.String(prompt));
        message.AddValue(OSCValue.Int(seconds));
        foreach (string option in voteOptions) message.AddValue(OSCValue.String(option));
        transmitter.Send(message);
    }

    // closes the vote now and lets the count decide.
    public void CloseVote() => transmitter.Send(new OSCMessage("/vote/close"));

    // closes the vote and calls it for one option (from 0), whatever the count. the real counts are unaffected.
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

    // abandons the vote without a result.
    public void CancelVote() => transmitter.Send(new OSCMessage("/vote/cancel"));

    // handles /vote/opened: stores the new prompt and options and resets the tally.
    private void OnOpened(OSCMessage message)
    {
        // the values are voteId, prompt, seconds, then one per option.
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

    // handles /vote/tally: replaces the per-option counts.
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

    // handles /vote/result: closes the vote and reports the winner.
    private void OnResult(OSCMessage message)
    {
        // the values are winnerIndex, winnerLabel, totalVotes, tie, forced (older relays omit forced).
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

    // handles /vote/cancelled: closes the vote with no result.
    private void OnCancelled(OSCMessage message)
    {
        Enqueue(() =>
        {
            IsOpen = false;
            LastResult = null;
            Cancelled?.Invoke();
        });
    }

    // handles /audience/count: updates the number of connected phones.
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
