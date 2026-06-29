using UnityEngine;

public class FloatingDashboard : MonoBehaviour
{
private Transform cameraTransform;
    
    [Header("Floating Settings")]
    [SerializeField] private bool lookAtCamera = true;
    [SerializeField] private float floatSpeed = 0.5f;
    [SerializeField] private float floatHeight = 0.1f;

    private Vector3 startPosition;

    void Start()
    {
        // Cache the main camera transform
        if (Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }
        
        startPosition = transform.position;

        // If this object also has a MachineInfoUI component, that component
        // already handles billboard rotation in LateUpdate (facing the camera
        // with a 180° offset). Avoid both components fighting over
        // transform.rotation every frame by disabling our own look-at here.
        if (GetComponent<MachineInfoUI>() != null)
            lookAtCamera = false;
    }

    void Update()
    {
        // 1. Face the camera (Billboard effect)
        if (lookAtCamera && cameraTransform != null)
        {
            // Rotate the UI to perfectly face the player camera
            transform.LookAt(transform.position + cameraTransform.forward);
        }

        // 2. Gentle floating idle animation
        float newY = startPosition.y + Mathf.Sin(Time.time * floatSpeed) * floatHeight;
        transform.position = new Vector3(transform.position.x, newY, transform.position.z);
    }
}