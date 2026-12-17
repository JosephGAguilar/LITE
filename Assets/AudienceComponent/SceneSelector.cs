using UnityEngine;

// a placeholder for scene-select buttons; it currently just logs which button was pressed.
public class SceneSelector : MonoBehaviour
{
    // logs the name of the button object this is attached to, for testing button wiring.
    public void PrintButtonName()
    {
        Debug.Log(gameObject.name);
    }
}
