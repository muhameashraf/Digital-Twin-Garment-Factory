using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;

public class MachineClickHandler : MonoBehaviour
{
    // No infoPanel reference here anymore.
    // Each machine owns its panel via MachineData.infoUI

    private MachineData currentOpen;

    void Start()
    {
        // NOTE: Mover.Start() also sets these same cursor values. That's
        // intentional duplication so either script keeps working if used on
        // its own in a test scene — if you change the cursor behavior here,
        // update Mover.cs too.
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible   = true;
    }

    void Update()
    {
        if (Mouse.current == null) return;
        if (!Mouse.current.leftButton.wasPressedThisFrame) return;

        // Correct UI check for New Input System
        var ped = new PointerEventData(EventSystem.current)
        {
            position = Mouse.current.position.ReadValue()
        };
        var results = new System.Collections.Generic.List<RaycastResult>();
        EventSystem.current.RaycastAll(ped, results);
        if (results.Count > 0) return; // clicked a UI element

        Ray ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());

        if (Physics.Raycast(ray, out RaycastHit hit, 100f))
        {
            MachineData machine = hit.collider.GetComponentInParent<MachineData>();
            if (machine != null)
            {
                if (machine.infoUI == null)
                {
                    Debug.LogWarning($"[MachineClickHandler] {machine.StationID} has no infoUI assigned in MachineData.");
                    return;
                }
                if (currentOpen == machine)
                {
                    // Same machine clicked again — toggle off
                    machine.infoUI.Hide();
                    currentOpen = null;
                }
                
                else
                {
                    // Close previous panel if one was open
                    if (currentOpen != null && currentOpen.infoUI != null)
                        currentOpen.infoUI.Hide();

                    machine.infoUI.Show(machine, hit.transform);
                    currentOpen = machine;
                }
                return;
            }
        }

        // Clicked empty space — close whatever is open
        if (currentOpen != null && currentOpen.infoUI != null)
            currentOpen.infoUI.Hide();
        currentOpen = null;
    }
}
