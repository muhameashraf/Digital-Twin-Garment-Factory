using UnityEngine;
using UnityEngine.InputSystem;

public class Mover : MonoBehaviour
{
    [SerializeField] float moveSpeed = 10f;
    [SerializeField] float mouseSensitivity = 100f;
    [Tooltip("Degrees per second for keyboard-driven rotation (Q/E yaw, Z/X pitch).")]
    [SerializeField] float keyboardRotateSpeed = 90f;

    float xRotation = 0f;
    Camera playerCamera;
    Vector3 cameraBaseLocalEuler;

    Quaternion startRotation;
    float startCameraXRotation;

    void Start()
    {
        PrintInstructions();
        playerCamera = GetComponentInChildren<Camera>();
        // Remember the camera's original local Y/Z rotation (set up in the
        // Editor, e.g. facing 180° relative to the body) so LookAround()
        // only ever overrides the pitch (X) and never snaps Y/Z back to 0.
        cameraBaseLocalEuler = playerCamera != null ? playerCamera.transform.localEulerAngles : Vector3.zero;
        Debug.Log("Camera found: " + playerCamera);

        // Remember the starting rotation so the "R" key can reset the camera
        // rig's facing/pitch back to center/home at any time.
        startRotation = transform.rotation;
        startCameraXRotation = xRotation;

        // Cursor.lockState = CursorLockMode.Locked;
        // NOTE: MachineClickHandler.Start() also sets these same cursor values.
        // That's intentional duplication so either script keeps working if used
        // on its own in a test scene — if you change the cursor behavior here,
        // update MachineClickHandler.cs too.
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void Update()
    {
        MovePlayer();
        LookAround();
        HandleReset();
    }

    void PrintInstructions()
    {
        Debug.Log("Welcome to the game! Use WASD/arrows to move, mouse or QE/ZX to look around, R to reset the camera.");
    }

    void MovePlayer()
    {
        if (Keyboard.current == null) return;

        Vector2 input = Vector2.zero;
        if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed)    input.y += 1f;
        if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed)  input.y -= 1f;
        if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) input.x += 1f;
        if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed)  input.x -= 1f;

        float xValue = input.x * Time.deltaTime * moveSpeed;
        float yValue = 0f;
        float zValue = input.y * Time.deltaTime * moveSpeed;
        // The camera is mounted facing 180° relative to this body's forward
        // axis (see cameraBaseLocalEuler in Start/LookAround), so invert both
        // movement axes here to match what the camera actually shows.
        transform.Translate(-xValue, yValue, -zValue); // Space.Self
    }

    void LookAround()
    {
        float mouseX = 0f;
        float mouseY = 0f;

        if (Mouse.current != null)
        {
            Vector2 mouseDelta = Mouse.current.delta.ReadValue();
            mouseX = mouseDelta.x * mouseSensitivity * Time.deltaTime;
            mouseY = mouseDelta.y * mouseSensitivity * Time.deltaTime;
        }

        // Q/E drive the same yaw as mouse X; Z/X drive the same pitch as
        // mouse Y, so keyboard and mouse rotation blend seamlessly - both can
        // be used interchangeably, even within the same frame.
        if (Keyboard.current != null)
        {
            float keyboardYaw = 0f;
            if (Keyboard.current.eKey.isPressed) keyboardYaw += 1f;
            if (Keyboard.current.qKey.isPressed) keyboardYaw -= 1f;
            mouseX += keyboardYaw * keyboardRotateSpeed * Time.deltaTime;

            float keyboardPitch = 0f;
            if (Keyboard.current.xKey.isPressed) keyboardPitch += 1f;
            if (Keyboard.current.zKey.isPressed) keyboardPitch -= 1f;
            mouseY += keyboardPitch * keyboardRotateSpeed * Time.deltaTime;
        }

        if (mouseX == 0f && mouseY == 0f) return;

        transform.Rotate(Vector3.up * mouseX);

        xRotation -= mouseY;
        xRotation = Mathf.Clamp(xRotation, -90f, 90f);

        ApplyCameraPitch();
    }

    void ApplyCameraPitch()
    {
        if (playerCamera != null)
            playerCamera.transform.localRotation = Quaternion.Euler(xRotation, cameraBaseLocalEuler.y, cameraBaseLocalEuler.z);
        else if (Camera.main != null)
            Camera.main.transform.localRotation = Quaternion.Euler(xRotation, cameraBaseLocalEuler.y, cameraBaseLocalEuler.z);
    }

    /// <summary>"R" resets the camera rig's rotation (yaw + pitch) back to its starting facing. Position is left untouched.</summary>
    void HandleReset()
    {
        if (Keyboard.current == null) return;
        if (!Keyboard.current.rKey.wasPressedThisFrame) return;

        ResetCamera();
    }

    /// <summary>Resets body rotation (yaw) and camera pitch back to where they started. Callable from a UI button too.</summary>
    public void ResetCamera()
    {
        transform.rotation = startRotation;
        xRotation = startCameraXRotation;
        ApplyCameraPitch();
    }
}