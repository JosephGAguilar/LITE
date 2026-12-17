using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// draws the live vote on the gm console: question, countdown, one bar per option, and connected phones.
// each bar image must be filled, horizontal, from the left. unused rows (up to eight) are hidden.
public class VoteTallyView : MonoBehaviour
{
    // the ui pieces for one option's bar.
    [Serializable]
    public class Row
    {
        public GameObject root;
        public TMP_Text label;
        public Image fill;
    }

    [SerializeField] private AudienceVotes votes;
    [SerializeField] private TMP_Text promptText;
    [SerializeField] private TMP_Text countdownText;
    [SerializeField] private TMP_Text audienceText;
    [SerializeField] private TMP_Text resultText;
    [SerializeField] private Row[] rows;

    // subscribes to vote events and draws the current state.
    private void OnEnable()
    {
        votes.Opened += Refresh;
        votes.TallyChanged += Refresh;
        votes.Closed += OnClosed;
        votes.Cancelled += Refresh;
        votes.AudienceCountChanged += RefreshAudience;
        Refresh();
        RefreshAudience();
    }

    // unsubscribes from vote events.
    private void OnDisable()
    {
        votes.Opened -= Refresh;
        votes.TallyChanged -= Refresh;
        votes.Closed -= OnClosed;
        votes.Cancelled -= Refresh;
        votes.AudienceCountChanged -= RefreshAudience;
    }

    // updates the countdown every frame; the bars only change when the tally does.
    private void Update()
    {
        if (countdownText == null) return;
        float left = votes.SecondsLeft;
        countdownText.text = left >= 0f ? $"{Mathf.CeilToInt(left)} s" : string.Empty;
    }

    // redraws the bars and shows the winner, noting whether it was forced or a tie.
    private void OnClosed(VoteResult result)
    {
        Refresh();
        if (resultText != null)
        {
            resultText.text = result.WinnerIndex >= 0
                ? $"Chosen: {result.WinnerLabel}{(result.WasForced ? " (called by you)" : result.WasTie ? " (tie)" : string.Empty)}"
                : "No votes cast";
        }
    }

    // redraws the question and every bar from the current tally.
    private void Refresh()
    {
        if (promptText != null) promptText.text = votes.Prompt;
        if (resultText != null && votes.IsOpen) resultText.text = string.Empty;

        int total = 0;
        foreach (int count in votes.Tally) total += count;

        // show one row per option, sized by its share of the total votes.
        for (int i = 0; i < rows.Length; i++)
        {
            bool used = i < votes.Options.Count;
            if (rows[i].root != null) rows[i].root.SetActive(used);
            if (!used) continue;

            int count = i < votes.Tally.Count ? votes.Tally[i] : 0;
            if (rows[i].label != null) rows[i].label.text = $"{votes.Options[i]}   {count}";
            if (rows[i].fill != null) rows[i].fill.fillAmount = total > 0 ? (float)count / total : 0f;
        }
    }

    // shows how many phones are connected.
    private void RefreshAudience()
    {
        if (audienceText != null) audienceText.text = $"{votes.AudienceCount} phones";
    }
}
