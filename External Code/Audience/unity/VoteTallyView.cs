using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Draws the live vote on the game master console: the question, a countdown, one bar per option,
/// and how many phones are connected. Each bar's Image must have Image Type = Filled,
/// Fill Method = Horizontal, Fill Origin = Left. Create up to eight rows; unused rows are hidden.
/// </summary>
public class VoteTallyView : MonoBehaviour
{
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

    private void OnDisable()
    {
        votes.Opened -= Refresh;
        votes.TallyChanged -= Refresh;
        votes.Closed -= OnClosed;
        votes.Cancelled -= Refresh;
        votes.AudienceCountChanged -= RefreshAudience;
    }

    private void Update()
    {
        // The countdown changes every frame; the bars only change when the tally does.
        if (countdownText == null) return;
        float left = votes.SecondsLeft;
        countdownText.text = left >= 0f ? $"{Mathf.CeilToInt(left)} s" : string.Empty;
    }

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

    private void Refresh()
    {
        if (promptText != null) promptText.text = votes.Prompt;
        if (resultText != null && votes.IsOpen) resultText.text = string.Empty;

        int total = 0;
        foreach (int count in votes.Tally) total += count;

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

    private void RefreshAudience()
    {
        if (audienceText != null) audienceText.text = $"{votes.AudienceCount} phones";
    }
}
