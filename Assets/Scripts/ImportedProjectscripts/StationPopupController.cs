// StationPopupController.cs
// -----------------------------------------------------------------------------
// One reusable popup Canvas, shown on top of whichever view (dashboard or 3D
// floor) is currently active, summarizing ONE station's full live data:
//   - header (station name / machine type / experience tier)
//   - the 3 model outputs (efficiency, bottleneck risk, anomaly) as gauges
//   - top-3 bottleneck attribution rows (same data FactoryManager already
//     computes via BottleneckAttribution, just re-shown here on demand)
//   - every raw sensor value (18 machine sensors)
//   - every worker biometric value (20 wearable fields)
//
// FactoryManager owns exactly one instance of this (built procedurally, same
// pattern as the rest of the dashboard) and calls Show(stationIndex) from:
//   - a "Details" button added to each dashboard panel
//   - Station3DVisual's click handler on the 3D floor
//
// This script does NOT poll or tick on its own -- it is a dumb display that
// FactoryManager.RefreshPopupIfOpen() pushes new values into once per second,
// for as long as it's open, so the numbers stay live while you're looking.
// -----------------------------------------------------------------------------

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class StationPopupController : MonoBehaviour
{
    private GameObject _root;          // full-screen dim backdrop + panel
    private Text _headerText;
    private Image _efficiencyFill;
    private Text _efficiencyText;
    private Image _bottleneckFill;
    private Text _bottleneckText;
    private Image _anomalyFill;
    private Text _anomalyText;
    private Text _attributionHeader;
    private readonly Text[] _attributionRows = new Text[3];
    private Transform _sensorListParent;
    private Transform _biometricListParent;
    private readonly Dictionary<string, Text> _sensorValueTexts = new Dictionary<string, Text>();
    private readonly Dictionary<string, Text> _biometricValueTexts = new Dictionary<string, Text>();

    public int OpenStationIndex { get; private set; } = -1;
    public bool IsOpen => _root != null && _root.activeSelf;

    /// <summary>Builds the (initially hidden) popup hierarchy under the given canvas transform.</summary>
    public void Build(Transform canvasParent)
    {
        _root = NewUIObject("StationPopupRoot", canvasParent);
        var rootRT = _root.GetComponent<RectTransform>();
        StretchFull(rootRT);
        _root.transform.SetAsLastSibling();

        // Dim backdrop -- click-through-blocking, click it to close.
        var backdropImg = _root.AddComponent<Image>();
        backdropImg.color = new Color(0, 0, 0, 0.6f);
        var backdropBtn = _root.AddComponent<Button>();
        backdropBtn.onClick.AddListener(Hide);

        // Centered card. Fixed width, height grows with content.
        GameObject card = NewUIObject("Card", _root.transform);
        var cardRT = card.GetComponent<RectTransform>();
        cardRT.anchorMin = new Vector2(0.5f, 0.5f);
        cardRT.anchorMax = new Vector2(0.5f, 0.5f);
        cardRT.pivot = new Vector2(0.5f, 0.5f);
        cardRT.sizeDelta = new Vector2(640, 760);
        card.AddComponent<Image>().color = new Color(0.13f, 0.13f, 0.15f, 0.98f);
        // swallow clicks so they don't fall through to the backdrop
        card.AddComponent<Button>().transition = Selectable.Transition.None;

        var cardLayout = card.AddComponent<VerticalLayoutGroup>();
        cardLayout.padding = new RectOffset(18, 18, 14, 14);
        cardLayout.spacing = 8;
        cardLayout.childForceExpandWidth = true;
        cardLayout.childForceExpandHeight = false;

        // Close button, top-right-ish (simple: a row with header + X)
        GameObject headerRow = NewUIObject("HeaderRow", card.transform);
        var headerRowLayout = headerRow.AddComponent<HorizontalLayoutGroup>();
        headerRowLayout.childForceExpandWidth = false;
        headerRowLayout.childAlignment = TextAnchor.MiddleLeft;
        headerRow.AddComponent<LayoutElement>().minHeight = 30;

        _headerText = CreateText(headerRow.transform, "Station", 18, FontStyle.Bold);
        _headerText.GetComponent<LayoutElement>().flexibleWidth = 1f;

        GameObject closeBtnGO = NewUIObject("CloseButton", headerRow.transform);
        closeBtnGO.AddComponent<LayoutElement>().minWidth = 28;
        var closeImg = closeBtnGO.AddComponent<Image>();
        closeImg.color = new Color(0.45f, 0.18f, 0.18f, 1f);
        var closeBtn = closeBtnGO.AddComponent<Button>();
        closeBtn.onClick.AddListener(Hide);
        var closeLabel = CreateText(closeBtnGO.transform, "X", 14, FontStyle.Bold);
        StretchFull(closeLabel.GetComponent<RectTransform>());
        closeLabel.alignment = TextAnchor.MiddleCenter;

        // Gauges
        CreateText(card.transform, "Predicted efficiency", 12, FontStyle.Normal);
        (_efficiencyFill, _efficiencyText) = CreateGaugeBar(card.transform);
        CreateText(card.transform, "Bottleneck risk", 12, FontStyle.Normal);
        (_bottleneckFill, _bottleneckText) = CreateGaugeBar(card.transform);
        CreateText(card.transform, "Anomaly status", 12, FontStyle.Normal);
        (_anomalyFill, _anomalyText) = CreateGaugeBar(card.transform);

        // Attribution
        _attributionHeader = CreateText(card.transform, "Top contributing factors:", 12, FontStyle.Bold);
        _attributionHeader.color = new Color(1f, 0.82f, 0.35f);
        for (int r = 0; r < 3; r++)
        {
            _attributionRows[r] = CreateText(card.transform, "", 11, FontStyle.Normal);
            _attributionRows[r].color = new Color(0.85f, 0.85f, 0.88f);
        }

        // Scroll area for sensors + biometrics
        GameObject scrollGO = NewUIObject("PopupScroll", card.transform);
        scrollGO.AddComponent<LayoutElement>().flexibleHeight = 1f;
        var scrollRect = scrollGO.AddComponent<ScrollRect>();
        scrollGO.AddComponent<Image>().color = new Color(0, 0, 0, 0.15f);
        scrollRect.horizontal = false;
        scrollRect.vertical = true;

        GameObject viewportGO = NewUIObject("Viewport", scrollGO.transform);
        StretchFull(viewportGO.GetComponent<RectTransform>());
        viewportGO.AddComponent<Image>().color = new Color(0, 0, 0, 0.01f);
        viewportGO.AddComponent<Mask>().showMaskGraphic = false;
        scrollRect.viewport = viewportGO.GetComponent<RectTransform>();

        GameObject contentGO = NewUIObject("Content", viewportGO.transform);
        var contentRT = contentGO.GetComponent<RectTransform>();
        contentRT.anchorMin = new Vector2(0, 1);
        contentRT.anchorMax = new Vector2(1, 1);
        contentRT.pivot = new Vector2(0.5f, 1f);
        var contentLayout = contentGO.AddComponent<VerticalLayoutGroup>();
        contentLayout.spacing = 10;
        contentLayout.padding = new RectOffset(8, 8, 8, 8);
        contentLayout.childForceExpandWidth = true;
        contentLayout.childForceExpandHeight = false;
        contentGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scrollRect.content = contentRT;

        // Machine sensors section
        CreateText(contentGO.transform, "Machine sensors", 13, FontStyle.Bold);
        GameObject sensorGrid = NewUIObject("SensorGrid", contentGO.transform);
        var sensorGridLayout = sensorGrid.AddComponent<GridLayoutGroup>();
        sensorGridLayout.cellSize = new Vector2(280, 22);
        sensorGridLayout.spacing = new Vector2(6, 2);
        sensorGridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        sensorGridLayout.constraintCount = 2;
        int sensorRows = Mathf.CeilToInt(SewingStationData.SensorDefinitions.Length / 2f);
        sensorGrid.AddComponent<LayoutElement>().minHeight = sensorRows * 24f;
        _sensorListParent = sensorGrid.transform;
        foreach (var def in SewingStationData.SensorDefinitions)
            _sensorValueTexts[def.name] = BuildKeyValueRow(_sensorListParent, def.name);

        // Worker biometrics section
        CreateText(contentGO.transform, "Worker biometrics", 13, FontStyle.Bold);
        GameObject biomGrid = NewUIObject("BiometricGrid", contentGO.transform);
        var biomGridLayout = biomGrid.AddComponent<GridLayoutGroup>();
        biomGridLayout.cellSize = new Vector2(280, 22);
        biomGridLayout.spacing = new Vector2(6, 2);
        biomGridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        biomGridLayout.constraintCount = 2;
        int biomRows = Mathf.CeilToInt(WorkerBiometrics.FieldDefinitions.Length / 2f);
        biomGrid.AddComponent<LayoutElement>().minHeight = biomRows * 24f;
        _biometricListParent = biomGrid.transform;
        foreach (var def in WorkerBiometrics.FieldDefinitions)
            _biometricValueTexts[def.name] = BuildKeyValueRow(_biometricListParent, def.name);

        _root.SetActive(false);
    }

    public void Show(int stationIndex)
    {
        OpenStationIndex = stationIndex;
        _root.transform.SetAsLastSibling();
        _root.SetActive(true);
    }

    public void Hide()
    {
        OpenStationIndex = -1;
        if (_root != null) _root.SetActive(false);
    }

    /// <summary>Pushes one station's current data into the popup. Cheap -- call every refresh tick while open.</summary>
    public void Refresh(
        SewingStationData station,
        WorkerBiometrics biometrics,
        float predictedEfficiency,
        float bottleneckProbability,
        bool isLineBottleneck,
        string anomalyClass,
        float anomalyProbability,
        List<BottleneckAttribution.FeatureImpact> attribution)
    {
        _headerText.text = $"{station.stationName}    Machine: {station.machineType}    Tier: {station.experienceTier}";

        SetGauge(_efficiencyFill, _efficiencyText, predictedEfficiency, 0f, 130f, $"{predictedEfficiency:F1}%");
        SetGauge(_bottleneckFill, _bottleneckText, bottleneckProbability, 0f, 1f,
            isLineBottleneck ? $"BOTTLENECK ({bottleneckProbability:P0})" : $"normal  [risk: {bottleneckProbability:P0}]");
        bool isAbnormal = anomalyClass != "Normal";
        SetGauge(_anomalyFill, _anomalyText, anomalyProbability, 0f, 1f,
            isAbnormal ? $"{anomalyClass} ({anomalyProbability:P0})" : $"Normal ({anomalyProbability:P0})");

        for (int r = 0; r < 3; r++)
        {
            if (attribution != null && r < attribution.Count)
            {
                var imp = attribution[r];
                _attributionRows[r].text = $"{imp.featureName}  [{imp.direction}]  now: {imp.currentValue:F1}  (-{imp.probabilityDrop:P0})";
                _attributionRows[r].gameObject.SetActive(true);
            }
            else
            {
                _attributionRows[r].gameObject.SetActive(false);
            }
        }

        foreach (var def in SewingStationData.SensorDefinitions)
            _sensorValueTexts[def.name].text = $"{def.name}: {station.Sensors[def.name].value:F2}";

        foreach (var def in WorkerBiometrics.FieldDefinitions)
            _biometricValueTexts[def.name].text = $"{def.name}: {biometrics.Values[def.name]:F2}";
    }

    private void SetGauge(Image fill, Text label, float value, float min, float max, string displayText)
    {
        float t = Mathf.InverseLerp(min, max, value);
        var rt = fill.rectTransform;
        rt.anchorMax = new Vector2(Mathf.Clamp01(t), rt.anchorMax.y);
        fill.color = Color.Lerp(new Color(0.25f, 0.75f, 0.35f), new Color(0.85f, 0.25f, 0.2f), t);
        label.text = displayText;
    }

    private Text BuildKeyValueRow(Transform parent, string featureName)
    {
        GameObject row = NewUIObject($"Row_{featureName}", parent);
        var text = row.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 11;
        text.color = new Color(0.85f, 0.85f, 0.88f);
        text.text = featureName;
        text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        return text;
    }

    // ---------------------------- low-level UI helpers (mirrors FactoryManager's) ----------------------------

    private GameObject NewUIObject(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    private void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private Text CreateText(Transform parent, string content, int fontSize, FontStyle style)
    {
        GameObject go = NewUIObject("Text", parent);
        go.AddComponent<LayoutElement>();
        var text = go.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = Color.white;
        text.text = content;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    private (Image fill, Text label) CreateGaugeBar(Transform parent)
    {
        GameObject barGO = NewUIObject("GaugeBar", parent);
        barGO.AddComponent<LayoutElement>().minHeight = 26;
        var rt = barGO.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(0, 26);
        barGO.AddComponent<Image>().color = new Color(0.25f, 0.25f, 0.28f, 1f);

        GameObject fillGO = NewUIObject("Fill", barGO.transform);
        var fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0, 0);
        fillRT.anchorMax = new Vector2(0, 1);
        fillRT.offsetMin = Vector2.zero;
        fillRT.offsetMax = Vector2.zero;
        var fillImg = fillGO.AddComponent<Image>();
        fillImg.color = new Color(0.3f, 0.75f, 0.35f, 1f);

        GameObject labelGO = NewUIObject("Label", barGO.transform);
        StretchFull(labelGO.GetComponent<RectTransform>());
        var label = labelGO.AddComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 13;
        label.color = Color.white;
        label.alignment = TextAnchor.MiddleCenter;
        label.text = "--";

        return (fillImg, label);
    }
}
