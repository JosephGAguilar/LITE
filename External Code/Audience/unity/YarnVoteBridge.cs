using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Yarn.Unity;

/// <summary>
/// Lets a Yarn script run an audience vote and branch on the result.
///
///   <<vote "What do you do?" 20 "Hide in the diner" "Run for the car">>
///   <<if last_vote_index() == 0>>
///       The diner door slams behind you.
///   <<else>>
///       You sprint for the car.
///   <<endif>>
///
/// <<vote prompt seconds option1 option2 [option3] [option4]>> pauses the dialogue until the vote
/// closes (when the timer ends, or the game master closes it). If nobody voted, the fallback
/// option is used so the story always continues. last_vote() returns the winning label.
///
/// Add this to one GameObject in the scene and assign the AudienceVotes. Commands and functions are
/// static so Yarn finds them without a GameObject name; the scene copy only supplies the references.
/// Written against the Yarn Spinner docs for static IEnumerator commands (2.x and 3.x). If your
/// version rejects the optional parameters, pass all four options every time.
/// </summary>
public class YarnVoteBridge : MonoBehaviour
{
    [SerializeField] private AudienceVotes votes;

    [Tooltip("Option index to use when nobody voted (0 = the first option).")]
    [SerializeField] private int fallbackIndex = 0;

    private static YarnVoteBridge instance;
    private static string lastLabel = string.Empty;
    private static int lastIndex = -1;

    private void Awake()
    {
        instance = this;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    [YarnCommand("vote")]
    public static IEnumerator Vote(string prompt, int seconds, string option1, string option2,
                                   string option3 = null, string option4 = null)
    {
        if (instance == null || instance.votes == null)
        {
            Debug.LogError("YarnVoteBridge: add it to the scene and assign the AudienceVotes.");
            yield break;
        }

        var options = new List<string> { option1, option2 };
        if (!string.IsNullOrEmpty(option3)) options.Add(option3);
        if (!string.IsNullOrEmpty(option4)) options.Add(option4);

        AudienceVotes audience = instance.votes;
        bool finished = false;
        VoteResult result = default;

        Action<VoteResult> onClosed = r => { result = r; finished = true; };
        Action onCancelled = () => { finished = true; };
        audience.Closed += onClosed;
        audience.Cancelled += onCancelled;

        audience.OpenVote(prompt, options.ToArray(), seconds);
        while (!finished) yield return null;

        audience.Closed -= onClosed;
        audience.Cancelled -= onCancelled;

        int chosen = result.WinnerIndex >= 0 ? result.WinnerIndex
                   : Mathf.Clamp(instance.fallbackIndex, 0, options.Count - 1);
        lastIndex = chosen;
        lastLabel = options[chosen];
    }

    [YarnFunction("last_vote")]
    public static string LastVote() => lastLabel;

    [YarnFunction("last_vote_index")]
    public static int LastVoteIndex() => lastIndex;
}
