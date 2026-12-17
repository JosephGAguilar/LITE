using TMPro;
using UnityEngine;

// the audience-facing vote banner on the LED screen. it fades in with the question and a countdown when a vote opens,
// shows the result for a few seconds after it closes, then fades out. it only changes transparency, never active state.
public class VoteNoticeView : MonoBehaviour
{
    [SerializeField] private AudienceVotes votes;

    [Header("The banner")]
    [Tooltip("A child of the canvas with a CanvasGroup on it. Everything below lives inside it.")]
    [SerializeField] private CanvasGroup panel;
    [SerializeField] private TMP_Text headlineText;      // "vote now!"
    [SerializeField] private TMP_Text promptText;        // the question.
    [SerializeField] private TMP_Text optionsText;       // optional: the choices, on one line.
    [SerializeField] private TMP_Text countdownText;     // optional.
    [SerializeField] private TMP_Text joinText;          // optional fixed line, e.g. "scan the code to join".

    [Header("Wording")]
    [SerializeField] private string openHeadline = "Vote now!";
    [SerializeField] private string resultHeadline = "The audience chose";
    [SerializeField] private string calledHeadline = "The story goes";
    [SerializeField] private string noVotesText = "No votes were cast";
    [TextArea] [SerializeField] private string joinMessage = "Scan the code and vote on your phone";

    [Header("Timing")]
    [SerializeField] private float fadeSeconds = 0.25f;
    [Tooltip("How long the result stays up after the vote closes. 0 = fade out straight away.")]
    [SerializeField] private float resultSeconds = 4f;

    [Header("Attention sound (optional)")]
    [SerializeField] private AudioClip chime;
    [Range(0f, 1f)] [SerializeField] private float chimeVolume = 0.8f;

    private enum Mode { Hidden, Open, Result }
    private Mode mode = Mode.Hidden;
    private float hideAt;

    // starts the banner hidden and sets the fixed join line. display 2 is switched on by ActivateDisplays.
    private void Awake()
    {
        if (panel != null) { panel.alpha = 0f; panel.blocksRaycasts = false; panel.interactable = false; }
        if (joinText != null) joinText.text = joinMessage;
    }

    // checks setup and subscribes to vote events.
    private void OnEnable()
    {
        if (votes == null || panel == null) { Debug.LogError("VoteNoticeView: assign AudienceVotes and the Panel.", this); enabled = false; return; }
        votes.Opened += OnOpened;
        votes.Closed += OnClosed;
        votes.Cancelled += OnCancelled;
    }

    // unsubscribes from vote events.
    private void OnDisable()
    {
        if (votes == null) return;
        votes.Opened -= OnOpened;
        votes.Closed -= OnClosed;
        votes.Cancelled -= OnCancelled;
    }

    // fills in the question and options, shows the banner, and plays the chime.
    private void OnOpened()
    {
        mode = Mode.Open;
        if (headlineText != null) headlineText.text = openHeadline;
        if (promptText != null) promptText.text = votes.Prompt;
        if (optionsText != null) optionsText.text = string.Join("   /   ", votes.Options);
        if (chime != null) PlayChime();
    }

    // switches the banner to show the result, then schedules it to hide.
    private void OnClosed(VoteResult result)
    {
        if (resultSeconds <= 0f) { mode = Mode.Hidden; return; }

        mode = Mode.Result;
        hideAt = Time.unscaledTime + resultSeconds;
        if (headlineText != null) headlineText.text = result.WasForced ? calledHeadline : resultHeadline;
        if (promptText != null) promptText.text = result.WinnerIndex >= 0 ? result.WinnerLabel : noVotesText;
        if (optionsText != null) optionsText.text = string.Empty;
        if (countdownText != null) countdownText.text = string.Empty;
    }

    // hides the banner when a vote is cancelled.
    private void OnCancelled() => mode = Mode.Hidden;

    // updates the countdown and fades and scales the banner toward its target visibility.
    private void Update()
    {
        if (mode == Mode.Result && Time.unscaledTime >= hideAt) mode = Mode.Hidden;

        if (mode == Mode.Open && countdownText != null)
        {
            float left = votes.SecondsLeft;
            countdownText.text = left >= 0f ? Mathf.CeilToInt(left).ToString() : string.Empty;
        }

        float target = mode == Mode.Hidden ? 0f : 1f;
        panel.alpha = fadeSeconds > 0f
            ? Mathf.MoveTowards(panel.alpha, target, Time.unscaledDeltaTime / fadeSeconds)
            : target;
        float pop = Mathf.Lerp(0.92f, 1f, panel.alpha);            // eases up to full size as it fades in.
        panel.transform.localScale = new Vector3(pop, pop, 1f);
    }

    // plays the chime on a throwaway object, so the sound isn't tied to the panel.
    private void PlayChime()
    {
        var go = new GameObject("VoteChime");
        var src = go.AddComponent<AudioSource>();
        src.spatialBlend = 0f;
        src.PlayOneShot(chime, chimeVolume);
        Destroy(go, chime.length + 0.2f);
    }
}
