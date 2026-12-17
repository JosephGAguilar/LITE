using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The game master's vote buttons. Put it on the console canvas next to VoteTallyView.
///
///   Open vote       sends the selected question to every phone (Prev / Next pick which one)
///   Close now       lets the count decide
///   Cancel          abandons the vote with no result
///   Call buttons    close the vote and call it for the option you pick, whatever the count
///
/// The call buttons only appear while a vote is open, and show the live option labels, so they work
/// for votes opened from the admin web page too. Everything here is plain methods, so you can also
/// hook them to your own buttons or a Stream Deck through UnityEvents.
/// </summary>
public class VoteConsole : MonoBehaviour
{
    [Serializable]
    public class Prompt
    {
        [Tooltip("Shown in the dropdown and on the console only.")]
        public string name = "Diner";
        [TextArea(1, 3)] public string question = "What do you do?";
        public string[] options = { "Hide in the diner", "Run for the car" };
        [Tooltip("0 = stays open until you press Close or call it.")]
        public int seconds = 0;
    }

    [SerializeField] private AudienceVotes votes;

    [Header("Prompts")]
    [SerializeField] private Prompt[] prompts =
    {
        new Prompt { name = "Diner", question = "What do you do?", options = new[] { "Hide in the diner", "Run for the car" } },
    };
    [SerializeField] private TMP_Text selectedPromptText;       // optional: "2 / 5  Diner"

    [Header("Buttons (all optional)")]
    [SerializeField] private Button openButton;
    [SerializeField] private Button previousButton;
    [SerializeField] private Button nextButton;
    [SerializeField] private Button closeButton;
    [SerializeField] private Button cancelButton;

    [Header("Call-it buttons (create up to 8 and drag them in order)")]
    [SerializeField] private Button[] callButtons;
    [Tooltip("Ask for a second click within this many seconds before calling a vote. 0 = call on one click.")]
    [SerializeField] private float confirmWindow = 1.5f;

    private int selected;
    private int armed = -1;          // call button waiting for its confirming click
    private float armedUntil;

    private void OnEnable()
    {
        if (votes == null) { Debug.LogError("VoteConsole: assign AudienceVotes.", this); enabled = false; return; }

        Hook(openButton, OpenSelected);
        Hook(previousButton, Previous);
        Hook(nextButton, Next);
        Hook(closeButton, votes.CloseVote);
        Hook(cancelButton, votes.CancelVote);
        for (int i = 0; i < callButtons.Length; i++)
        {
            int index = i;                                   // capture a copy for the lambda
            Hook(callButtons[i], () => Call(index));
        }

        votes.Opened += Refresh;
        votes.Closed += OnClosed;
        votes.Cancelled += Refresh;
        Refresh();
    }

    private void OnDisable()
    {
        if (votes == null) return;
        Unhook(openButton); Unhook(previousButton); Unhook(nextButton); Unhook(closeButton); Unhook(cancelButton);
        foreach (Button b in callButtons) Unhook(b);
        votes.Opened -= Refresh;
        votes.Closed -= OnClosed;
        votes.Cancelled -= Refresh;
    }

    private static void Hook(Button b, Action a) { if (b != null) b.onClick.AddListener(() => a()); }
    private static void Unhook(Button b) { if (b != null) b.onClick.RemoveAllListeners(); }

    private void Update()
    {
        if (armed >= 0 && Time.unscaledTime > armedUntil) { armed = -1; Refresh(); }
    }

    // ------------------------------------------------------------------ actions

    /// <summary>Send the selected prompt to every phone.</summary>
    public void OpenSelected()
    {
        if (prompts.Length == 0) return;
        Prompt p = prompts[selected];
        votes.OpenVote(p.question, p.options, p.seconds);
        Advance(1);                                          // ready with the next question
    }

    public void Next() => Advance(1);
    public void Previous() => Advance(-1);

    private void Advance(int step)
    {
        if (prompts.Length == 0) return;
        selected = (selected + step + prompts.Length) % prompts.Length;
        Refresh();
    }

    /// <summary>Close the vote and call it for option <paramref name="index"/> (from 0).</summary>
    public void Call(int index)
    {
        if (!votes.IsOpen) return;
        if (confirmWindow > 0f && armed != index)            // first click arms, second click calls
        {
            armed = index;
            armedUntil = Time.unscaledTime + confirmWindow;
            Refresh();
            return;
        }
        armed = -1;
        votes.ForceVote(index);
    }

    // ------------------------------------------------------------------ display

    private void OnClosed(VoteResult result) { armed = -1; Refresh(); }

    private void Refresh()
    {
        bool open = votes.IsOpen;

        if (selectedPromptText != null)
        {
            selectedPromptText.text = prompts.Length == 0
                ? "No prompts"
                : $"{selected + 1} / {prompts.Length}   {prompts[selected].name}";
        }
        if (openButton != null) openButton.interactable = prompts.Length > 0;   // opening again replaces a live vote
        if (closeButton != null) closeButton.interactable = open;
        if (cancelButton != null) cancelButton.interactable = open;

        for (int i = 0; i < callButtons.Length; i++)
        {
            Button b = callButtons[i];
            if (b == null) continue;
            bool used = open && i < votes.Options.Count;
            b.gameObject.SetActive(used);
            if (!used) continue;

            TMP_Text label = b.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                label.text = armed == i
                    ? $"Click again: {votes.Options[i]}"
                    : $"Call: {votes.Options[i]}";
            }
        }
    }
}
