using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// plays backing tracks from ui buttons on the console canvas. each track's button starts it, replacing
// whatever was playing. Play, Stop and TogglePause are public, so cues or vote results can call them too.
public class TrackPlayer : MonoBehaviour
{
    // one playable track and the button that starts it.
    [Serializable]
    public class Track
    {
        [Tooltip("Shown on the button and in the now-playing line.")]
        public string title = "Song";
        public AudioClip clip;
        [Range(0f, 1f)] public float volume = 1f;
        public bool loop = false;
        [Tooltip("The button that plays this track. Its label is set to the title for you.")]
        public Button button;
    }

    [Tooltip("Optional. Leave empty and one is created.")]
    [SerializeField] private AudioSource source;
    [SerializeField] private Track[] tracks;

    [Header("Optional controls and display")]
    [SerializeField] private Button stopButton;
    [SerializeField] private Button pauseButton;                 // press once to pause, again to resume.
    [SerializeField] private TMP_Text nowPlayingText;            // e.g. "title   1:23 / 3:45".
    [SerializeField] private Image progressFill;                 // image type must be filled, horizontal.
    [SerializeField] private float fadeOutSeconds = 0.8f;

    public event Action<int> Started;
    public event Action Finished;

    public int CurrentIndex { get; private set; } = -1;
    public bool IsPlaying => source != null && source.isPlaying;

    private bool paused;
    private Coroutine fade;
    private float trackVolume = 1f;

    // creates a non-spatial audio source if none was assigned.
    private void Awake()
    {
        if (source == null)
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;                            // plain stereo, not positioned in the scene.
        }
    }

    // wires each track button to Play, labels it, and wires the stop and pause buttons.
    private void OnEnable()
    {
        for (int i = 0; i < tracks.Length; i++)
        {
            int index = i;                                       // copy for the lambda.
            Button b = tracks[i].button;
            if (b == null) continue;
            b.onClick.AddListener(() => Play(index));
            TMP_Text label = b.GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = tracks[i].title;
        }
        if (stopButton != null) stopButton.onClick.AddListener(Stop);
        if (pauseButton != null) pauseButton.onClick.AddListener(TogglePause);
    }

    // removes all the button listeners.
    private void OnDisable()
    {
        foreach (Track t in tracks) if (t.button != null) t.button.onClick.RemoveAllListeners();
        if (stopButton != null) stopButton.onClick.RemoveListener(Stop);
        if (pauseButton != null) pauseButton.onClick.RemoveListener(TogglePause);
    }

    // starts the track at index from the beginning, cancelling any fade in progress.
    public void Play(int index)
    {
        if (index < 0 || index >= tracks.Length || tracks[index].clip == null)
        {
            Debug.LogWarning($"TrackPlayer: track {index} has no clip.", this);
            return;
        }
        if (fade != null) { StopCoroutine(fade); fade = null; }

        Track t = tracks[index];
        source.Stop();
        source.clip = t.clip;
        source.loop = t.loop;
        trackVolume = t.volume;
        source.volume = trackVolume;
        source.Play();

        CurrentIndex = index;
        paused = false;
        Started?.Invoke(index);
    }

    // fades out and stops using the default fade time.
    public void Stop() => Stop(fadeOutSeconds);

    // fades out over fadeSeconds and stops. 0 (or a paused track) cuts instantly.
    public void Stop(float fadeSeconds)
    {
        if (!source.isPlaying && !paused) return;
        if (fade != null) StopCoroutine(fade);
        if (fadeSeconds <= 0f || paused) { EndNow(); return; }
        fade = StartCoroutine(FadeOut(fadeSeconds));
    }

    // pauses the current track, or resumes it if it is already paused.
    public void TogglePause()
    {
        if (CurrentIndex < 0) return;
        if (paused) { source.UnPause(); paused = false; }
        else if (source.isPlaying) { source.Pause(); paused = true; }
    }

    // lowers the volume to zero over the given time, then stops.
    private IEnumerator FadeOut(float seconds)
    {
        float start = source.volume;
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            source.volume = Mathf.Lerp(start, 0f, t / seconds);
            yield return null;
        }
        fade = null;
        EndNow();
    }

    // stops playback immediately, restores the volume, and raises Finished.
    private void EndNow()
    {
        source.Stop();
        source.volume = trackVolume;
        paused = false;
        CurrentIndex = -1;
        Finished?.Invoke();
    }

    // detects tracks that ended on their own and updates the now-playing text and progress bar.
    private void Update()
    {
        // a track that reached its end by itself (not paused, not looping, not fading).
        if (CurrentIndex >= 0 && !paused && fade == null && !source.isPlaying)
        {
            CurrentIndex = -1;
            Finished?.Invoke();
        }

        if (nowPlayingText != null)
        {
            nowPlayingText.text = CurrentIndex < 0
                ? string.Empty
                : $"{tracks[CurrentIndex].title}   {Clock(source.time)} / {Clock(source.clip.length)}{(paused ? "   (paused)" : "")}";
        }
        if (progressFill != null)
        {
            progressFill.fillAmount = CurrentIndex < 0 ? 0f : source.time / Mathf.Max(source.clip.length, 0.01f);
        }
    }

    // formats seconds as m:ss.
    private static string Clock(float seconds)
    {
        int s = Mathf.FloorToInt(seconds);
        return $"{s / 60}:{s % 60:00}";
    }
}
