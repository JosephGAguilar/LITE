using UnityEngine;

// the rectangle in the digital set that the overhead camera's view maps onto.
// position it so the yellow gizmo sits on the set's floor; mapping uses local x (width) and z (depth).
public class StagePlane : MonoBehaviour
{
    [Header("Size of the playable area, in world units")]
    [SerializeField] private float width = 8f;
    [SerializeField] private float depth = 5f;

    [Header("Which part of the camera image is the stage? (0-1)")]
    [Tooltip("Corner of the stage in the camera image, as a fraction of the frame. " +
             "Use this to crop away parts of the camera view that aren't the stage.")]
    [SerializeField] private Vector2 cropMin = Vector2.zero;
    [SerializeField] private Vector2 cropMax = Vector2.one;

    [Header("Orientation fixes")]
    [Tooltip("Tick if moving right in real life moves left in Unity.")]
    [SerializeField] private bool invertX;
    [Tooltip("Tick if moving upstage in real life moves downstage in Unity.")]
    [SerializeField] private bool invertDepth;

    [Tooltip("Keep hitboxes inside the rectangle even if a marker is detected outside the crop area.")]
    [SerializeField] private bool clampToStage = true;

    // converts a normalized camera position (0,0 is the image's top-left, y down) into a world-space point on the stage.
    public Vector3 NormalizedToWorld(Vector2 normalized)
    {
        // remap from the cropped camera region to 0-1 across the stage.
        float spanX = Mathf.Max(cropMax.x - cropMin.x, 0.0001f);
        float spanY = Mathf.Max(cropMax.y - cropMin.y, 0.0001f);

        float u = (normalized.x - cropMin.x) / spanX;   // 0 is the left edge of the stage, 1 is the right edge.
        float v = (normalized.y - cropMin.y) / spanY;   // 0 is the top of the image, 1 is the bottom.

        if (clampToStage)
        {
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);
        }

        // centre on the plane's origin and scale to world units.
        float x = (u - 0.5f) * width * (invertX ? -1f : 1f);
        float z = (0.5f - v) * depth * (invertDepth ? -1f : 1f);   // image "up" maps to +z by default.

        return transform.TransformPoint(new Vector3(x, 0f, z));
    }

    // draws the stage rectangle in the scene view.
    private void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(width, 0.02f, depth));
    }
}
