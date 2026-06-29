// UIHelper.cs
// -----------------------------------------------------------------------
// Shared procedural UI utilities used by FactoryManager,
// FactoryGlobalSummary, StationPopupController, and any future UI script.
//
// Eliminates the 4 identical copies of CreateText / NewUIObject /
// StretchFull / CreateGaugeBar that were scattered across the codebase.
//
// All methods are static -- no MonoBehaviour needed.
// -----------------------------------------------------------------------

using UnityEngine;
using UnityEngine.UI;

public static class UIHelper
{
    private static Font _builtinFont;
    private static Font BuiltinFont
    {
        get
        {
            if (_builtinFont == null)
                _builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return _builtinFont;
        }
    }

    // ── Layout helpers ──────────────────────────────────────────────────

    public static GameObject NewUIObject(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    public static void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    // ── Text ────────────────────────────────────────────────────────────

    public static Text CreateText(
        Transform parent, string content, int fontSize,
        FontStyle style = FontStyle.Normal,
        TextAnchor alignment = TextAnchor.UpperLeft,
        Color? color = null)
    {
        var go = NewUIObject("Text", parent);
        go.AddComponent<LayoutElement>();
        var t = go.AddComponent<Text>();
        t.font = BuiltinFont;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.color = color ?? Color.white;
        t.text = content;
        t.alignment = alignment;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    // ── Gauge bar ───────────────────────────────────────────────────────

    public static (Image fill, Text label) CreateGaugeBar(Transform parent, int height = 26)
    {
        var barGO = NewUIObject("GaugeBar", parent);
        barGO.AddComponent<LayoutElement>().minHeight = height;
        barGO.AddComponent<Image>().color = new Color(0.25f, 0.25f, 0.28f);

        var fillGO = NewUIObject("Fill", barGO.transform);
        var fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0, 0);
        fillRT.anchorMax = new Vector2(0, 1);
        fillRT.offsetMin = fillRT.offsetMax = Vector2.zero;
        var fillImg = fillGO.AddComponent<Image>();
        fillImg.color = new Color(0.30f, 0.75f, 0.35f);

        var labelGO = NewUIObject("Label", barGO.transform);
        StretchFull(labelGO.GetComponent<RectTransform>());
        var label = labelGO.AddComponent<Text>();
        label.font = BuiltinFont;
        label.fontSize = 13;
        label.color = Color.white;
        label.alignment = TextAnchor.MiddleCenter;
        label.text = "--";

        return (fillImg, label);
    }

    // ── Update an existing gauge bar ────────────────────────────────────

    public static void UpdateGauge(
        Image fill, Text label, float value, float min, float max,
        string displayText,
        Color lowColor  = default,
        Color highColor = default)
    {
        if (lowColor  == default) lowColor  = new Color(0.25f, 0.75f, 0.35f);
        if (highColor == default) highColor = new Color(0.85f, 0.25f, 0.20f);

        float t = Mathf.InverseLerp(min, max, value);
        var rt = fill.rectTransform;
        rt.anchorMax = new Vector2(Mathf.Clamp01(t), rt.anchorMax.y);
        fill.color = Color.Lerp(lowColor, highColor, t);
        if (label != null) label.text = displayText;
    }

    // ── Button ──────────────────────────────────────────────────────────

    public static Button CreateButton(
        Transform parent, string labelText,
        Color bgColor = default, int height = 26)
    {
        if (bgColor == default) bgColor = new Color(0.22f, 0.35f, 0.55f);

        var go = NewUIObject("Button", parent);
        go.AddComponent<LayoutElement>().minHeight = height;
        go.AddComponent<Image>().color = bgColor;
        var btn = go.AddComponent<Button>();

        var lbl = CreateText(go.transform, labelText, 12, FontStyle.Bold,
                             TextAnchor.MiddleCenter);
        StretchFull(lbl.GetComponent<RectTransform>());
        return btn;
    }

    // ── Slider ──────────────────────────────────────────────────────────

    public static Slider CreateSlider(Transform parent, float min, float max, float startValue)
    {
        var sliderGO = NewUIObject("Slider", parent);
        sliderGO.AddComponent<LayoutElement>().minHeight = 18;

        var slider = sliderGO.AddComponent<Slider>();

        var bg = NewUIObject("Background", sliderGO.transform);
        StretchFull(bg.GetComponent<RectTransform>());
        bg.AddComponent<Image>().color = new Color(0.30f, 0.30f, 0.33f);

        var fillArea = NewUIObject("Fill Area", sliderGO.transform);
        StretchFull(fillArea.GetComponent<RectTransform>());
        var fill = NewUIObject("Fill", fillArea.transform);
        var fillImg = fill.AddComponent<Image>();
        fillImg.color = new Color(0.30f, 0.55f, 0.85f);
        var fillRT = fill.GetComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0, 0);
        fillRT.anchorMax = new Vector2(0, 1);
        fillRT.offsetMin = fillRT.offsetMax = Vector2.zero;
        slider.fillRect = fillRT;

        var handleArea = NewUIObject("Handle Slide Area", sliderGO.transform);
        StretchFull(handleArea.GetComponent<RectTransform>());
        var handle = NewUIObject("Handle", handleArea.transform);
        var handleImg = handle.AddComponent<Image>();
        handleImg.color = Color.white;
        var handleRT = handle.GetComponent<RectTransform>();
        handleRT.sizeDelta = new Vector2(10, 0);
        slider.handleRect = handleRT;
        slider.targetGraphic = handleImg;

        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = startValue;
        return slider;
    }

    // ── Toggle ──────────────────────────────────────────────────────────

    public static Toggle CreateToggle(Transform parent, bool startOn)
    {
        var toggleGO = NewUIObject("Toggle", parent);
        toggleGO.AddComponent<LayoutElement>().minHeight = 18;
        toggleGO.GetComponent<RectTransform>().sizeDelta = new Vector2(18, 18);

        var toggle = toggleGO.AddComponent<Toggle>();

        var bg = NewUIObject("Background", toggleGO.transform);
        StretchFull(bg.GetComponent<RectTransform>());
        bg.AddComponent<Image>().color = new Color(0.30f, 0.30f, 0.33f);

        var check = NewUIObject("Checkmark", bg.transform);
        var checkRT = check.GetComponent<RectTransform>();
        checkRT.anchorMin = new Vector2(0.2f, 0.2f);
        checkRT.anchorMax = new Vector2(0.8f, 0.8f);
        checkRT.offsetMin = checkRT.offsetMax = Vector2.zero;
        var checkImg = check.AddComponent<Image>();
        checkImg.color = new Color(0.30f, 0.85f, 0.40f);

        toggle.graphic = checkImg;
        toggle.targetGraphic = bg.GetComponent<Image>();
        toggle.isOn = startOn;
        return toggle;
    }

    // ── KPI card (a titled mini-card for a single metric) ───────────────

    public static (Text titleText, Text valueText) CreateKpiCard(
        Transform parent, string title, string initialValue,
        Color cardColor = default)
    {
        if (cardColor == default) cardColor = new Color(0.18f, 0.18f, 0.22f);

        var card = NewUIObject($"KPI_{title}", parent);
        card.AddComponent<Image>().color = cardColor;
        var layout = card.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(8, 8, 6, 6);
        layout.spacing = 2;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        card.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        card.AddComponent<LayoutElement>().flexibleWidth = 1f;

        var titleText = CreateText(card.transform, title, 10, FontStyle.Normal,
                                   TextAnchor.UpperLeft, new Color(0.6f, 0.6f, 0.65f));
        titleText.GetComponent<LayoutElement>().minHeight = 14;

        var valueText = CreateText(card.transform, initialValue, 16, FontStyle.Bold,
                                   TextAnchor.UpperLeft, Color.white);
        valueText.GetComponent<LayoutElement>().minHeight = 22;

        return (titleText, valueText);
    }
}
