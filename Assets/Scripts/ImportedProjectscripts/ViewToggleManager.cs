// ViewToggleManager.cs
// ─────────────────────────────────────────────────────────────────────────────
// Manages toggling between the 3D factory floor (Display 1) and the scrollable
// Dashboard canvas (Display 2). Attach to any persistent GameObject.
//
// SETUP:
//   1. Attach this script to the same GameObject as FactoryManager.
//   2. Assign "dashboardCanvas" in the Inspector (the DashboardScroll canvas
//      that FactoryManager builds -- or drag the Canvas root).
//   3. The 3D camera GameObject is auto-found by tag "MainCamera" (or assign).
//   4. Press Play. A floating toggle button appears bottom-right of screen.
// ─────────────────────────────────────────────────────────────────────────────

using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public class ViewToggleManager : MonoBehaviour
{
    [Header("References (auto-found if left empty)")]
    public Canvas  dashboardCanvas;   // the 2D dashboard
    public Camera  sceneCamera;       // the 3D floor camera

    // ── runtime state ──────────────────────────────────────────────────────
    private bool   _showingDashboard = false;
    private Canvas _overlayCanvas;   // lives on Display 1 always
    private Button _toggleBtn;
    private Text   _toggleLabel;
    private Image  _toggleBg;

    // animation
    private Coroutine _pulseRoutine;

    // ── colours ────────────────────────────────────────────────────────────
    static readonly Color ColScene     = new Color(0.18f, 0.52f, 0.90f, 1f);
    static readonly Color ColDashboard = new Color(0.20f, 0.75f, 0.45f, 1f);

    void Start()
    {
        if (sceneCamera == null) sceneCamera = Camera.main;

        BuildOverlayCanvas();

        // find dashboard canvas built by FactoryManager
        if (dashboardCanvas == null)
        {
            var canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include);
            foreach (var c in canvases)
            {
                if (c.name == "DashboardCanvas" || c.name.Contains("Dashboard"))
                { dashboardCanvas = c; break; }
            }
        }

        if (dashboardCanvas != null)
            dashboardCanvas.gameObject.SetActive(false);

        _pulseRoutine = StartCoroutine(PulseButton());
    }

    void BuildOverlayCanvas()
    {
        var go = new GameObject("ViewToggleOverlay", typeof(RectTransform));
        _overlayCanvas = go.AddComponent<Canvas>();
        _overlayCanvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        _overlayCanvas.sortingOrder = 99;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution  = new Vector2(1600, 900);
        go.AddComponent<GraphicRaycaster>();
        EventSystem_Compat.EnsureExists();

        // ── Button container ───────────────────────────────────────────────
        var btnGO = new GameObject("ToggleViewButton", typeof(RectTransform));
        btnGO.transform.SetParent(go.transform, false);

        var rt = btnGO.GetComponent<RectTransform>();
        rt.anchorMin        = new Vector2(1, 0);
        rt.anchorMax        = new Vector2(1, 0);
        rt.pivot            = new Vector2(1, 0);
        rt.anchoredPosition = new Vector2(-24, 90); // sits above the HUD bottom strip
        rt.sizeDelta        = new Vector2(210, 54);

        // drop shadow
        var shadow = new GameObject("Shadow", typeof(RectTransform));
        shadow.transform.SetParent(btnGO.transform, false);
        var shadowRT        = shadow.GetComponent<RectTransform>();
        shadowRT.anchorMin  = Vector2.zero; shadowRT.anchorMax = Vector2.one;
        shadowRT.offsetMin  = new Vector2(-4, -6); shadowRT.offsetMax = new Vector2(4, 0);
        var shadowImg       = shadow.AddComponent<Image>();
        shadowImg.color     = new Color(0, 0, 0, 0.40f);
        shadowImg.raycastTarget = false;

        // background
        _toggleBg       = btnGO.AddComponent<Image>();
        _toggleBg.color = ColScene;

        // indicator dot
        var dotGO = new GameObject("Dot", typeof(RectTransform));
        dotGO.transform.SetParent(btnGO.transform, false);
        var dotRT               = dotGO.GetComponent<RectTransform>();
        dotRT.anchorMin         = new Vector2(0, 0.5f);
        dotRT.anchorMax         = new Vector2(0, 0.5f);
        dotRT.pivot             = new Vector2(0, 0.5f);
        dotRT.anchoredPosition  = new Vector2(16, 0);
        dotRT.sizeDelta         = new Vector2(14, 14);
        var dotImg              = dotGO.AddComponent<Image>();
        dotImg.color            = new Color(1, 1, 1, 0.85f);
        dotImg.raycastTarget    = false;

        // label
        var labelGO = new GameObject("Label", typeof(RectTransform));
        labelGO.transform.SetParent(btnGO.transform, false);
        var labelRT         = labelGO.GetComponent<RectTransform>();
        labelRT.anchorMin   = Vector2.zero; labelRT.anchorMax = Vector2.one;
        labelRT.offsetMin   = new Vector2(38, 0); labelRT.offsetMax = Vector2.zero;
        _toggleLabel        = labelGO.AddComponent<Text>();
        _toggleLabel.font        = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        _toggleLabel.fontSize    = 16;
        _toggleLabel.fontStyle   = FontStyle.Bold;
        _toggleLabel.color       = Color.white;
        _toggleLabel.alignment   = TextAnchor.MiddleCenter;
        _toggleLabel.text        = "📊  Dashboard";
        _toggleLabel.raycastTarget = false;

        // button
        _toggleBtn = btnGO.AddComponent<Button>();
        var colors                  = _toggleBtn.colors;
        colors.highlightedColor     = new Color(1.1f, 1.1f, 1.1f, 1f);
        colors.pressedColor         = new Color(0.82f, 0.82f, 0.82f, 1f);
        _toggleBtn.colors           = colors;
        _toggleBtn.targetGraphic    = _toggleBg;
        _toggleBtn.onClick.AddListener(ToggleView);
    }

    public void ToggleView()
    {
        _showingDashboard = !_showingDashboard;

        if (dashboardCanvas != null)
            dashboardCanvas.gameObject.SetActive(_showingDashboard);

        var hud = FindAnyObjectByType<FactoryHUDOverlay>();
        if (hud != null) hud.gameObject.SetActive(!_showingDashboard);

        if (_showingDashboard)
        {
            _toggleLabel.text = "🏭  3D Floor";
            _toggleBg.color   = ColDashboard;
        }
        else
        {
            _toggleLabel.text = "📊  Dashboard";
            _toggleBg.color   = ColScene;
        }

        StartCoroutine(PopScale(_toggleBtn.GetComponent<RectTransform>()));
    }

    IEnumerator PulseButton()
    {
        var rt = _toggleBtn.GetComponent<RectTransform>();
        while (true)
        {
            float t = 0f;
            while (t < 1f)
            {
                t += Time.deltaTime * 1.4f;
                float s = 1f + Mathf.Sin(t * Mathf.PI) * 0.04f;
                rt.localScale = new Vector3(s, s, 1f);
                yield return null;
            }
            rt.localScale = Vector3.one;
            yield return new WaitForSeconds(2.5f);
        }
    }

    IEnumerator PopScale(RectTransform rt)
    {
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * 6f;
            float s = 1f + Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI) * 0.14f;
            rt.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
        rt.localScale = Vector3.one;
    }
}
