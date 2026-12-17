using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// the gm's vote buttons: open the selected question, close it, cancel it, or call it for a chosen option.
// call buttons only appear while a vote is open. every action is a public method, so other buttons can use them.
public class VoteConsole : MonoBehaviour
{
    // one prepared question and its options.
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
    [SerializeField] private TMP_Text selectedPromptText;       // optional, e.g. "2 / 5  diner".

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
    private int armed = -1;          // the call button waiting for its confirming click.
    private float armedUntil;

    // wires every button to its action and subscribes to vote events.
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
            int index = i;                                   // capture a copy for the lambda.
            Hook(callButtons[i], () => Call(index));
        }

        votes.Opened += Refresh;
        votes.Closed += OnClosed;
        votes.Cancelled += Refresh;
        Refresh();
    }

    // removes the button listeners and unsubscribes from vote events.
    private void OnDisable()
    {
        if (votes == null) return;
        Unhook(openButton); Unhook(previousButton); Unhook(nextButton); Unhook(closeButton); Unhook(cancelButton);
        foreach (Button b in callButtons) Unhook(b);
        votes.Opened -= Refresh;
        votes.Closed -= OnClosed;
        votes.Cancelled -= Refresh;
    }

    // adds a click listener to a button, if the button is assigned.
    private static void Hook(Button b, Action a) { if (b != null) b.onClick.AddListener(() => a()); }

    // removes all click listeners from a button, if the button is assigned.
    private static void Unhook(Button b) { if (b != null) b.onClick.RemoveAllListeners(); }

    // disarms a call button whose confirm window has run out.
    private void Update()
    {
        if (armed >= 0 && Time.unscaledTime > armedUntil) { armed = -1; Refresh(); }
    }

    // sends the selected prompt to every phone, then selects the next one.
    public void OpenSelected()
    {
        if (prompts.Length == 0) return;
        Prompt p = prompts[selected];
        votes.OpenVote(p.question, p.options, p.seconds);
        Advance(1);
    }

    // selects the next prompt.
    public void Next() => Advance(1);

    // selects the previous prompt.
    public void Previous() => Advance(-1);

    // moves the selection by step, wrapping around the list.
    private void Advance(int step)
    {
        if (prompts.Length == 0) return;
        selected = (selected + step + prompts.Length) % prompts.Length;
        Refresh();
    }

    // closes the vote and calls it for the option at index (from 0). with a confirm window, the first click only arms it.
    public void Call(int index)
    {
        if (!votes.IsOpen) return;
        if (confirmWindow > 0f && armed != index)
        {
            armed = index;
            armedUntil = Time.unscaledTime + confirmWindow;
            Refresh();
            return;
        }
        armed = -1;
        votes.ForceVote(index);
    }

    // disarms any call button and redraws when a vote closes.
    private void OnClosed(VoteResult result) { armed = -1; Refresh(); }

    // updates the prompt label, button states, and call button labels.
    private void Refresh()
    {
        bool open = votes.IsOpen;

        if (selectedPromptText != null)
        {
            selectedPromptText.text = prompts.Length == 0
                ? "No prompts"
                : $"{selected + 1} / {prompts.Length}   {prompts[selected].name}";
        }
        if (openButton != null) openButton.interactable = prompts.Length > 0;   // opening again replaces a live vote.
        if (closeButton != null) closeButton.interactable = open;
        if (cancelButton != null) cancelButton.interactable = open;

        // show one call button per live option, labelled with that option.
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
