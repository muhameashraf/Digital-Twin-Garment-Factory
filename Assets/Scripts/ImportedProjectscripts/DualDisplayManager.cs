// DualDisplayManager.cs
// ─────────────────────────────────────────────────────────────────────────────
// TRUE two-monitor output: Display 1 (physical monitor 1) always shows the
// 3D factory floor; Display 2 (physical monitor 2) always shows the
// dashboard. Nothing is hidden or toggled -- both render every frame on
// separate OS windows. This is different from ViewToggle.cs, which only
// shows/hides UI on a single screen; that script is left untouched and can
// still be used as a single-monitor fallback if you ever unplug the second
// display.
//
// HOW UNITY MULTI-DISPLAY ACTUALLY WORKS (read before changing anything):
//   - A Camera only shows up on a second monitor if its targetDisplay is set
//     to 1 (Display 2) AND Display.displays[1] has been Activate()'d.
//   - A Screen-Space-Overlay Canvas also has its own targetDisplay field and
//     renders independently of any camera -- it does NOT need a camera
//     pointed at the same display, it just needs canvas.targetDisplay set.
//   - Display.displays[1].Activate() only does anything meaningful in a
//     STANDALONE BUILD with a second monitor physically connected. In the
//     Editor, Unity can't spawn a real second OS window for Play Mode --
//     you have to open a second "Display 2" tab in the Game View and drag
//     that tab's window out onto the second monitor yourself. This script
//     handles the build case automatically and logs a reminder for the
//     Editor case.
//
// SETUP:
//   1. Attach this script to the same GameObject as FactoryManager (or any
//      persistent GameObject -- GameManager works well).
//   2. Assign "floorCamera" to FactoryFloorCamera, OR leave empty and it
//      will be found automatically by name.
//   3. Leave "dashboardCanvas" empty -- FactoryManager builds the dashboard
//      Canvas procedurally at runtime under the name "DashboardCanvas", and
//      this script finds + configures it right after.
//   4. In Build Settings, make sure both monitors are connected before
//      launching the build. The dashboard will appear on whichever monitor
//      Windows/macOS reports as Display 2.
//   5. In the Editor: Window > General > Game, then the "Display" dropdown
//      at the top of the Game view lets you add a "Display 2" tab. Drag
//      that tab out and move its floating window onto your second monitor.
//      This script still sets targetDisplay correctly either way.
// ─────────────────────────────────────────────────────────────────────────────

using UnityEngine;
using UnityEngine.UI;

public class DualDisplayManager : MonoBehaviour
{
    [Header("References (auto-found if left empty)")]
    public Camera floorCamera;       // 3D factory floor -> Display 1
    public Canvas dashboardCanvas;   // procedurally-built dashboard -> Display 2

    [Header("Display indices (0 = Display 1, 1 = Display 2, ...)")]
    public int floorDisplayIndex = 0;
    public int dashboardDisplayIndex = 1;

    [Header("Behaviour")]
    [Tooltip("If true, also forces Main Camera (the dashboard's background camera, if any) onto the dashboard display.")]
    public bool routeMainCameraToDashboard = true;

    private bool _secondDisplayActive;

    void Awake()
    {
        // Display.displays[1].Activate() must happen as early as possible,
        // before the dashboard canvas tries to render to it. Awake (not
        // Start) so this wins the race against FactoryManager.Start(),
        // which builds the dashboard Canvas.
        TryActivateSecondDisplay();
    }

    void Start()
    {
        if (floorCamera == null)
        {
            var go = GameObject.Find("FactoryFloorCamera");
            if (go != null) floorCamera = go.GetComponent<Camera>();
        }

        if (floorCamera != null)
        {
            floorCamera.targetDisplay = floorDisplayIndex;
            floorCamera.enabled = true; // dual-display: always on, never toggled off
        }
        else
        {
            Debug.LogWarning("DualDisplayManager: FactoryFloorCamera not found -- Display 1 won't show the 3D floor.");
        }

        // The dashboard Canvas is built procedurally by FactoryManager in its
        // own Start(). Script execution order between two different Start()
        // calls isn't guaranteed, so poll for it for a few frames instead of
        // assuming it already exists this frame.
        if (dashboardCanvas == null)
            StartCoroutine(WaitForDashboardCanvas());
        else
            ConfigureDashboardCanvas(dashboardCanvas);
    }

private System.Collections.IEnumerator WaitForDashboardCanvas()
    {
        for (int i = 0; i < 120; i++) // up to ~2s at 60fps
        {
            // Find the dashboard by CONTENT, not by name. FactoryManager's
            // BuildDashboard() calls FindAnyObjectByType<Canvas>() and
            // reuses whatever Canvas already exists in the scene (it does
            // NOT always create a fresh one named "DashboardCanvas" --
            // e.g. in this project it ends up reusing ToggleViewCanvas).
            // "DashboardScroll" is the one GameObject BuildDashboard()
            // always creates as a direct child of whichever canvas it
            // picked, so walking up from that is the only reliable way to
            // find the real dashboard canvas.
            var scrollGO = GameObject.Find("DashboardScroll");
            if (scrollGO != null)
            {
                var found = scrollGO.GetComponentInParent<Canvas>();
                if (found != null)
                {
                    dashboardCanvas = found;
                    ConfigureDashboardCanvas(found);
                    yield break;
                }
            }
            yield return null;
        }
        Debug.LogWarning("DualDisplayManager: never found a Canvas hosting 'DashboardScroll' -- Display 2 will stay blank.");
    }

    private void ConfigureDashboardCanvas(Canvas canvas)
    {
        canvas.targetDisplay = dashboardDisplayIndex;
        canvas.gameObject.SetActive(true); // dual-display: always on, never toggled off

        if (routeMainCameraToDashboard)
        {
            var mainCam = Camera.main;
            if (mainCam != null && mainCam != floorCamera)
            {
                mainCam.targetDisplay = dashboardDisplayIndex;
                mainCam.enabled = true;
            }
        }
    }

    private void TryActivateSecondDisplay()
    {
#if UNITY_STANDALONE || UNITY_EDITOR
        if (Display.displays.Length > 1)
        {
            // Display.displays[0] is always active and can't be Activate()'d
            // again; every index above 0 needs an explicit Activate() call
            // once before it will show anything.
            for (int i = 1; i < Display.displays.Length; i++)
            {
                Display.displays[i].Activate();
            }
            _secondDisplayActive = true;
            Debug.Log($"DualDisplayManager: activated {Display.displays.Length} displays.");
        }
        else
        {
            _secondDisplayActive = false;
            Debug.LogWarning(
                "DualDisplayManager: only one display detected. " +
                (Application.isEditor
                    ? "In the Editor, open a second 'Display 2' tab in the Game window (top-left dropdown) and drag it onto your second monitor -- Play Mode cannot auto-spawn a second OS window."
                    : "Connect a second monitor before launching the build, then relaunch."));
        }
#endif
    }

    public bool SecondDisplayActive => _secondDisplayActive;
}
