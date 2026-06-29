using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// Two toggle buttons - one in each view, top-right corner.
// Dashboard  → green  "🏭  Factory Floor"  button
// Floor view → blue   "📊  Dashboard"      button
public class ViewToggle : MonoBehaviour
{
    [Header("Cameras")]
    public Camera dashboardCamera;
    public Camera factoryFloorCamera;

    // kept for inspector compat
    public Canvas dashboardCanvas;
    public Text   buttonLabel;

    private bool _showingFloor = false;

    private Canvas _dashCanvas;
    private Canvas _hudCanvas;
    private Canvas _voCanvas;
    private Canvas _btnCanvas;   // dedicated top-level canvas just for the buttons

    private GameObject _dashToggleBtn;
    private GameObject _floorToggleBtn;

    void Start()
    {
        _showingFloor = false;
        StartCoroutine(Init());
    }

    IEnumerator Init()
    {
        // Wait for FactoryManager dashboard to build
        float waited = 0f;
        while (waited < 12f)
        {
            yield return new WaitForSeconds(0.25f);
            waited += 0.25f;
            var tvc = GameObject.Find("ToggleViewCanvas");
            if (tvc != null && tvc.transform.childCount > 1) break;
        }
        // Also wait for VO_Canvas
        while (waited < 15f && GameObject.Find("VO_Canvas") == null)
        {
            yield return new WaitForSeconds(0.25f);
            waited += 0.25f;
        }

        FindAllCanvases();
        BuildButtonCanvas();
        DestroyOldButtons();
        BuildDashBtn();
        BuildFloorBtn();
        ApplyState();
    }

    void FindAllCanvases()
    {
        foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (c.gameObject.name == "ToggleViewCanvas")    _dashCanvas = c;
            if (c.gameObject.name == "GamifiedFloorCanvas") _hudCanvas  = c;
            if (c.gameObject.name == "VO_Canvas")           _voCanvas   = c;
        }
    }

    void BuildButtonCanvas()
    {
        // Destroy old button canvas if exists
        var old = GameObject.Find("ToggleBtnCanvas");
        if (old != null) Destroy(old);

        var go = new GameObject("ToggleBtnCanvas", typeof(RectTransform));
        var c = go.AddComponent<Canvas>();
        c.renderMode   = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = 999;   // always on top of everything
        var cs = go.AddComponent<CanvasScaler>();
        cs.uiScaleMode        = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        cs.referenceResolution = new Vector2(1920, 1080);
        cs.matchWidthOrHeight  = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        _btnCanvas = c;
    }

    void DestroyOldButtons()
    {
        foreach (var name in new[]{ "ViewToggleBtn_Dash", "ViewToggleBtn_Floor", "ToggleViewButton" })
        {
            var o = GameObject.Find(name);
            if (o != null) Destroy(o);
        }
    }

    void BuildDashBtn()
    {
        _dashToggleBtn = MakeButton(
            "ViewToggleBtn_Dash",
            _btnCanvas.transform,
            "🏭  FACTORY FLOOR",
            new Color(0.08f, 0.52f, 0.28f, 0.97f),   // green
            new Color(0.12f, 0.70f, 0.38f, 1.00f)
        );
    }

    void BuildFloorBtn()
    {
        _floorToggleBtn = MakeButton(
            "ViewToggleBtn_Floor",
            _btnCanvas.transform,
            "📊  DASHBOARD",
            new Color(0.10f, 0.32f, 0.72f, 0.97f),   // blue
            new Color(0.18f, 0.48f, 0.92f, 1.00f)
        );
    }

    GameObject MakeButton(string name, Transform parent, string label, Color bg, Color hover)
    {
        // Outer container
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin        = new Vector2(1f, 1f);
        rt.anchorMax        = new Vector2(1f, 1f);
        rt.pivot            = new Vector2(1f, 1f);
        rt.sizeDelta        = new Vector2(240, 56);
        rt.anchoredPosition = new Vector2(-20f, -20f);

        // Shadow layer
        var shadow = new GameObject("Shadow", typeof(RectTransform));
        shadow.transform.SetParent(go.transform, false);
        var sRT = shadow.GetComponent<RectTransform>();
        sRT.anchorMin = Vector2.zero; sRT.anchorMax = Vector2.one;
        sRT.offsetMin = new Vector2(-3, -4); sRT.offsetMax = new Vector2(3, 2);
        shadow.AddComponent<Image>().color = new Color(0, 0, 0, 0.35f);

        // Main bg
        var img = go.AddComponent<Image>();
        img.color = bg;

        // Left accent bar
        var accent = new GameObject("Accent", typeof(RectTransform));
        accent.transform.SetParent(go.transform, false);
        var aRT = accent.GetComponent<RectTransform>();
        aRT.anchorMin = Vector2.zero; aRT.anchorMax = new Vector2(0f, 1f);
        aRT.offsetMin = Vector2.zero; aRT.offsetMax = new Vector2(5f, 0f);
        accent.AddComponent<Image>().color = new Color(1, 1, 1, 0.4f);

        var btn = go.AddComponent<Button>();
        var cols = ColorBlock.defaultColorBlock;
        cols.normalColor      = Color.white;
        cols.highlightedColor = hover;
        cols.pressedColor     = new Color(bg.r * 0.6f, bg.g * 0.6f, bg.b * 0.6f, 1f);
        cols.colorMultiplier  = 1f;
        btn.colors = cols; btn.targetGraphic = img;
        btn.onClick.AddListener(Toggle);

        // Inner layout
        var inner = new GameObject("Inner", typeof(RectTransform));
        inner.transform.SetParent(go.transform, false);
        var iRT = inner.GetComponent<RectTransform>();
        iRT.anchorMin = Vector2.zero; iRT.anchorMax = Vector2.one;
        iRT.offsetMin = new Vector2(8, 0); iRT.offsetMax = Vector2.zero;
        var hl = inner.AddComponent<HorizontalLayoutGroup>();
        hl.childAlignment        = TextAnchor.MiddleCenter;
        hl.spacing               = 0;
        hl.padding               = new RectOffset(10, 14, 0, 0);
        hl.childForceExpandWidth = false;
        hl.childForceExpandHeight= false;

        // Label
        var tGO = new GameObject("L", typeof(RectTransform));
        tGO.transform.SetParent(inner.transform, false);
        tGO.AddComponent<LayoutElement>().flexibleWidth = 1;
        var t = tGO.AddComponent<Text>();
        t.font               = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize           = 15;
        t.fontStyle          = FontStyle.Bold;
        t.color              = Color.white;
        t.text               = label;
        t.alignment          = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;

        // Sub-label
        var sub = new GameObject("Sub", typeof(RectTransform));
        sub.transform.SetParent(go.transform, false);
        var subRT = sub.GetComponent<RectTransform>();
        subRT.anchorMin        = new Vector2(0f, 0f);
        subRT.anchorMax        = new Vector2(1f, 0f);
        subRT.pivot            = new Vector2(0.5f, 0f);
        subRT.sizeDelta        = new Vector2(0f, 16f);
        subRT.anchoredPosition = new Vector2(0f, 0f);
        var subImg = sub.AddComponent<Image>();
        subImg.color = new Color(0, 0, 0, 0.25f);
        var subT = sub.AddComponent<Text>();
        subT.font               = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        subT.fontSize           = 9;
        subT.fontStyle          = FontStyle.Italic;
        subT.color              = new Color(1,1,1,0.7f);
        subT.text               = "click to switch view";
        subT.alignment          = TextAnchor.MiddleCenter;
        subT.horizontalOverflow = HorizontalWrapMode.Overflow;

        return go;
    }

    public void Toggle()
    {
        _showingFloor = !_showingFloor;

        // Re-find VO_Canvas in case it was built after Init
        if (_voCanvas == null)
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                if (c.gameObject.name == "VO_Canvas") { _voCanvas = c; break; }

        ApplyState();
    }

    void ApplyState()
    {
        bool floor = _showingFloor;

        if (dashboardCamera    != null) dashboardCamera.enabled    = !floor;
        if (factoryFloorCamera != null) factoryFloorCamera.enabled =  floor;
        if (_dashCanvas        != null) _dashCanvas.enabled        = !floor;
        if (_hudCanvas         != null) _hudCanvas.enabled         = true;
        if (_voCanvas          != null) _voCanvas.enabled          = true;

        // Show the button for the OTHER view
        if (_dashToggleBtn  != null) _dashToggleBtn.SetActive(!floor);
        if (_floorToggleBtn != null) _floorToggleBtn.SetActive( floor);

        if (buttonLabel != null)
            buttonLabel.text = floor ? "View Dashboard" : "View Factory Floor";
    }
}
