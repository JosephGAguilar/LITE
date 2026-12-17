using UnityEngine;
using UnityEngine.InputSystem;

// a simple wasd + space character controller for testing scenes from the keyboard.
[RequireComponent(typeof(CharacterController))]
public class testController : MonoBehaviour
{
    [SerializeField] private float moveSpeed = 5f;
    [SerializeField] private float jumpHeight = 2f;
    [SerializeField] private float gravity = -9.81f;

    private CharacterController characterController;
    private float verticalVelocity;

    // caches the character controller.
    private void Awake()
    {
        characterController = GetComponent<CharacterController>();
    }

    // reads keyboard input each frame and moves the character, handling jumping and gravity.
    private void Update()
    {
        // build a movement vector from the wasd keys.
        Vector2 input = Vector2.zero;
        if (Keyboard.current != null)
        {
            input = new Vector2(
                (Keyboard.current.dKey.isPressed ? 1f : 0f) - (Keyboard.current.aKey.isPressed ? 1f : 0f),
                (Keyboard.current.wKey.isPressed ? 1f : 0f) - (Keyboard.current.sKey.isPressed ? 1f : 0f));
        }

        // clamp so diagonal movement isn't faster than straight movement.
        Vector3 movement = new Vector3(input.x, 0f, input.y);
        movement = Vector3.ClampMagnitude(movement, 1f) * moveSpeed;

        if (characterController.isGrounded)
        {
            // a small downward push keeps the controller snapped to the ground.
            verticalVelocity = -0.5f;

            bool jumpPressed = Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;

            if (jumpPressed)
            {
                // the launch speed needed to reach jumpHeight under this gravity.
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }
        }

        verticalVelocity += gravity * Time.deltaTime;
        movement.y = verticalVelocity;
        characterController.Move(movement * Time.deltaTime);
    }
}
