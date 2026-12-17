using UnityEngine;

// turns on every connected monitor in a build, so the LED screen (display 2) gets a picture.
// put this on one object in the first scene. it does nothing in the editor.
public class ActivateDisplays : MonoBehaviour
{
    // activates every display after the main one and warns if only one is connected.
    private void Start()
    {
        Debug.Log($"ActivateDisplays: {Display.displays.Length} display(s) connected.");
        for (int i = 1; i < Display.displays.Length; i++)       // display 1 (index 0) is always on.
            Display.displays[i].Activate();

        if (Display.displays.Length < 2)
            Debug.LogWarning("ActivateDisplays: only one display found. Anything aimed at Display 2 won't be visible. " +
                             "Check the LED screen is connected and set to EXTEND, not mirror.");
    }
}
