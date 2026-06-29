using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Self-building column (bar) chart for UI Canvas: title, legend, one bar per
/// category, background grid, optional dashed threshold/target line, and
/// X/Y axis tick labels + axis titles - matching the dashboard mockup's
/// "work in progress per station" panel. Bars above the threshold
/// automatically switch to barColorAboveThreshold.
///
/// Fully reusable: SetData/SetRange/SetThreshold/SetTitle/SetAxisTitles/
/// SetValueSuffix/SetColors all work for any metric (WIP units, cycle time,
/// defect count, etc.) - just call them after dropping this component on any
/// RectTransform.
///
/// Starts empty: with no data it draws only the grid + threshold line
/// ("init with 0"). Call SetData to populate/update - it redraws
/// immediately. [ExecuteAlways] + OnValidate also make every Inspector field
/// update live in the Editor without entering Play mode, so the chart's
/// generated hierarchy is visible/saved directly in the Canvas.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(RectTransform))]
public class UIColumnChart : MonoBehaviour
{
    [Header("Title")]
    [SerializeField] private bool showTitle = true;
    [SerializeField] private string chartTitle = "Work in progress per station";
    [SerializeField] private ChartHAlign titleAlign = ChartHAlign.Left;
    [SerializeField] private float titleFontSize = 16f;
    [SerializeField] private float titleHeight = 26f;

    [Header("Legend")]
    [SerializeField] private bool showLegend = true;
    [SerializeField] private ChartHAlign legendAlign = ChartHAlign.Left;
    [SerializeField] private string normalSeriesLabel = "Within target";
    [SerializeField] private string aboveThresholdLabel = "Bottleneck";
    [SerializeField] private string thresholdSeriesLabel = "Target";
    [SerializeField] private float legendHeight = 22f;
    [Tooltip("Horizontal gap between legend items.")]
    [SerializeField] private float legendItemSpacing = 16f;

    [Header("Axis range")]
    [SerializeField] private float minValue = 0f;
    [SerializeField] private float maxValue = 40f;
    [Tooltip("When enabled, the max is computed from the data (and threshold) plus padding instead of the fixed value above. Min stays as set (usually 0).")]
    [SerializeField] private bool autoRangeY = false;
    [SerializeField] private float autoRangePaddingPercent = 15f;
    [SerializeField] private int yAxisTicks = 4;
    [SerializeField] private string valueSuffix = "";

    [Header("Axis titles")]
    [SerializeField] private bool showAxisTitles = true;
    [SerializeField] private string xAxisTitle = "Station";
    [SerializeField] private string yAxisTitle = "WIP (units)";
    [SerializeField] private float xAxisTitleHeight = 18f;
    [SerializeField] private float yAxisTitleWidth = 18f;

    [Header("Threshold")]
    [Tooltip("Bars with a value above this switch to barColorAboveThreshold.")]
    [SerializeField] private bool useThreshold = true;
    [SerializeField] private float threshold = 16f;
    [SerializeField] private bool showThresholdLine = true;

    [Header("Colors")]
    [SerializeField] private Color barColorNormal = new Color(0.365f, 0.792f, 0.647f);
    [SerializeField] private Color barColorAboveThreshold = new Color(0.886f, 0.294f, 0.290f);
    [SerializeField] private Color thresholdLineColor = new Color(0.533f, 0.529f, 0.502f);
    [SerializeField] private Color backgroundColor = new Color(0.07f, 0.10f, 0.14f, 1f);
    [SerializeField] private Color gridColor = new Color(1f, 1f, 1f, 0.08f);
    [SerializeField] private Color textColor = new Color(0.85f, 0.85f, 0.85f, 1f);

    [Header("Style")]
    [Tooltip("Pixel gap between bars (and from the chart edges).")]
    [SerializeField] private float barSpacing = 8f;
    [Tooltip("Optional sprite for bars, e.g. a rounded-rect 9-slice sprite. Leave empty for flat rectangles.")]
    [SerializeField] private Sprite barSprite;
    [SerializeField] private float leftAxisWidth = 38f;
    [SerializeField] private float bottomAxisHeight = 20f;
    [SerializeField] private float fontSize = 12f;
    [Tooltip("Outer padding applied around the entire chart, inside this RectTransform.")]
    [SerializeField] private float outerPadding = 8f;
    [SerializeField] private TMP_FontAsset font;

    RectTransform contentRoot, plotArea, barsLayer, yAxisLayer, xAxisLayer;
    ChartGridRenderer grid;

    readonly List<float> data = new List<float>();
    List<string> labels;

    void Awake() => Rebuild();
    void OnEnable() => Rebuild();
    void OnRectTransformDimensionsChange() => Redraw();

#if UNITY_EDITOR
    void OnValidate()
    {
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this == null) return;
            Rebuild();
        };
    }
#endif

    // ---------------------------------------------------------------
    // Public API - call these from MQTT/data code to drive the chart.
    // ---------------------------------------------------------------

    /// <summary>Clears all bars and redraws as the empty/zero state.</summary>
    public void Init()
    {
        data.Clear();
        labels = null;
        Redraw();
    }

    public void SetRange(float min, float max)
    {
        minValue = min;
        maxValue = max;
        autoRangeY = false;
        Redraw();
    }

    /// <summary>Auto-computes the Y max from the data (and threshold) plus padding. Min stays fixed (usually 0).</summary>
    public void SetAutoRange(bool enabled, float paddingPercent = 15f)
    {
        autoRangeY = enabled;
        autoRangePaddingPercent = paddingPercent;
        Redraw();
    }

    public void SetThreshold(float value, bool show = true)
    {
        threshold = value;
        showThresholdLine = show;
        useThreshold = true;
        Redraw();
    }

    public void SetTitle(string title, bool show = true)
    {
        chartTitle = title;
        showTitle = show;
        Rebuild();
    }

    public void SetTitleAlign(ChartHAlign align)
    {
        titleAlign = align;
        Rebuild();
    }

    public void SetLegendAlign(ChartHAlign align)
    {
        legendAlign = align;
        Rebuild();
    }
    public void SetAxisTitles(string x, string y, bool show = true)
    {
        xAxisTitle = x;
        yAxisTitle = y;
        showAxisTitles = show;
        Rebuild();
    }

    public void SetSeriesLabels(string normal, string aboveThreshold, string thresholdLabel)
    {
        normalSeriesLabel = normal;
        aboveThresholdLabel = aboveThreshold;
        thresholdSeriesLabel = thresholdLabel;
        Rebuild();
    }

    public void SetValueSuffix(string suffix)
    {
        valueSuffix = suffix ?? string.Empty;
        Redraw();
    }

    public void SetAxisTicks(int ticks)
    {
        yAxisTicks = Mathf.Max(1, ticks);
        Redraw();
    }

    /// <summary>Replaces all bar values (and optional category labels) and redraws.</summary>
    public void SetData(IList<float> values, IList<string> categoryLabels = null)
    {
        data.Clear();
        if (values != null) data.AddRange(values);
        labels = categoryLabels != null ? new List<string>(categoryLabels) : null;
        Redraw();
    }

    public void SetColors(Color normal, Color aboveThreshold, Color thresholdLine, Color background, Color gridLine, Color text)
    {
        barColorNormal = normal;
        barColorAboveThreshold = aboveThreshold;
        thresholdLineColor = thresholdLine;
        backgroundColor = background;
        gridColor = gridLine;
        textColor = text;
        Rebuild();
    }


    static void ApplyHAlign(RectTransform r, ChartHAlign align)
    {
        var hlg = r.GetComponent<HorizontalLayoutGroup>();
        if (hlg != null)
        {
            hlg.childAlignment = align switch
            {
                ChartHAlign.Left => TextAnchor.MiddleLeft,
                ChartHAlign.Center => TextAnchor.MiddleCenter,
                _ => TextAnchor.MiddleRight,
            };
        }
        var text2 = r.GetComponent<TMP_Text>();
        if (text2 != null)
        {
            text2.alignment = align switch
            {
                ChartHAlign.Left => TextAlignmentOptions.MidlineLeft,
                ChartHAlign.Center => TextAlignmentOptions.Midline,
                _ => TextAlignmentOptions.MidlineRight,
            };
        }
    }


    // ---------------------------------------------------------------
    // Build / draw
    // ---------------------------------------------------------------

#if UNITY_EDITOR
    /// <summary>True if this object lives in a Prefab Asset being edited in isolation
    /// (Prefab Mode) or selected directly in the Project window - not a scene instance.</summary>
    bool IsEditingPrefabAsset()
    {
        if (gameObject.scene.IsValid() && gameObject.scene.isLoaded)
        {
            var stage = UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
            return stage != null && stage.IsPartOfPrefabContents(gameObject);
        }
        return UnityEditor.PrefabUtility.IsPartOfPrefabAsset(gameObject);
    }
#else
    bool IsEditingPrefabAsset() => false;
#endif
    /// <summary>Full structural rebuild: title, legend, plot area + grid, axis titles, axis labels, then content.</summary>
    public void Rebuild()
    {
        if (IsEditingPrefabAsset()) return;
        if (this == null || !gameObject) return;
        var root = (RectTransform)transform;
        ChartDrawUtils.ClearChildren(root);

        contentRoot = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
        contentRoot.SetParent(root, false);
        ChartDrawUtils.AnchorStretch(contentRoot, outerPadding, outerPadding, outerPadding, outerPadding);

        float topTotal = (showTitle ? titleHeight : 0f) + (showLegend ? legendHeight : 0f);
        float yTitleW = (showAxisTitles && !string.IsNullOrEmpty(yAxisTitle)) ? yAxisTitleWidth : 0f;
        float xTitleH = (showAxisTitles && !string.IsNullOrEmpty(xAxisTitle)) ? xAxisTitleHeight : 0f;
        float leftTotal = leftAxisWidth + yTitleW;
        float bottomTotal = bottomAxisHeight + xTitleH;

        if (showTitle)
        {
            var titleLayer = new GameObject("Title", typeof(RectTransform)).GetComponent<RectTransform>();
            titleLayer.SetParent(contentRoot, false);
            ChartDrawUtils.AnchorTopStrip(titleLayer, 0f, titleHeight, 0f, 0f);
            var label = ChartDrawUtils.CreateLabel("TitleText", titleLayer, chartTitle, textColor, titleFontSize, font, TextAlignmentOptions.MidlineLeft);
            ChartDrawUtils.StretchFull((RectTransform)label.transform);
            ApplyHAlign((RectTransform)label.transform, titleAlign);
        }

        if (showLegend)
        {
            var legendLayer = new GameObject("Legend", typeof(RectTransform)).GetComponent<RectTransform>();
            legendLayer.SetParent(contentRoot, false);
            ChartDrawUtils.AnchorTopStrip(legendLayer, showTitle ? titleHeight : 0f, legendHeight, 0f, 0f);
            var hlg = legendLayer.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = legendItemSpacing;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            ChartDrawUtils.CreateLegendItem(legendLayer, normalSeriesLabel, barColorNormal, new Vector2(10f, 10f), textColor, fontSize, font);
            if (useThreshold)
                ChartDrawUtils.CreateLegendItem(legendLayer, aboveThresholdLabel, barColorAboveThreshold, new Vector2(10f, 10f), textColor, fontSize, font);
            if (showThresholdLine && useThreshold)
                ChartDrawUtils.CreateLegendItem(legendLayer, thresholdSeriesLabel, thresholdLineColor, new Vector2(14f, 2f), textColor, fontSize, font);
            ApplyHAlign(legendLayer, legendAlign);
        }

        plotArea = new GameObject("PlotArea", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        plotArea.SetParent(contentRoot, false);
        ChartDrawUtils.AnchorStretch(plotArea, leftTotal, bottomTotal, 0f, topTotal);

        grid = plotArea.gameObject.AddComponent<ChartGridRenderer>();
        grid.SetColors(backgroundColor, gridColor);
        grid.HorizontalLines = yAxisTicks;

        barsLayer = new GameObject("BarsLayer", typeof(RectTransform)).GetComponent<RectTransform>();
        barsLayer.SetParent(plotArea, false);
        ChartDrawUtils.StretchFull(barsLayer);

        if (yTitleW > 0f)
        {
            var yTitleLayer = new GameObject("YAxisTitle", typeof(RectTransform)).GetComponent<RectTransform>();
            yTitleLayer.SetParent(contentRoot, false);
            ChartDrawUtils.AnchorLeftColumn(yTitleLayer, 0f, yTitleW, bottomTotal, topTotal);
            var label = ChartDrawUtils.CreateRotatedLabel("YAxisTitleText", yTitleLayer, yAxisTitle, textColor, fontSize, font);
            var r = (RectTransform)label.transform;
            r.anchorMin = new Vector2(0.5f, 0.5f);
            r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(yTitleLayer.rect.height, yTitleW);
            r.anchoredPosition = Vector2.zero;
        }

        yAxisLayer = new GameObject("YAxisLabels", typeof(RectTransform)).GetComponent<RectTransform>();
        yAxisLayer.SetParent(contentRoot, false);
        ChartDrawUtils.AnchorLeftColumn(yAxisLayer, yTitleW, leftAxisWidth, bottomTotal, topTotal);

        xAxisLayer = new GameObject("XAxisLabels", typeof(RectTransform)).GetComponent<RectTransform>();
        xAxisLayer.SetParent(contentRoot, false);
        ChartDrawUtils.AnchorBottomStrip(xAxisLayer, xTitleH, bottomAxisHeight, leftTotal, 0f);

        if (xTitleH > 0f)
        {
            var xTitleLayer = new GameObject("XAxisTitle", typeof(RectTransform)).GetComponent<RectTransform>();
            xTitleLayer.SetParent(contentRoot, false);
            ChartDrawUtils.AnchorBottomStrip(xTitleLayer, 0f, xTitleH, leftTotal, 0f);
            var label = ChartDrawUtils.CreateLabel("XAxisTitleText", xTitleLayer, xAxisTitle, textColor, fontSize, font, TextAlignmentOptions.Center);
            ChartDrawUtils.StretchFull((RectTransform)label.transform);
        }

        Redraw();
    }


    /// <summary>Repaints chart content (grid lines, bars, axis tick labels) without rebuilding the layout layers.</summary>
    void Redraw()
    {
        if (plotArea == null) { Rebuild(); return; }
        Canvas.ForceUpdateCanvases();

        ChartDrawUtils.ClearChildren(barsLayer);
        ChartDrawUtils.ClearChildren(yAxisLayer);
        ChartDrawUtils.ClearChildren(xAxisLayer);

        float rangeMin = minValue, rangeMax = maxValue;
        if (autoRangeY) ComputeAutoRange(out rangeMin, out rangeMax);
        float range = Mathf.Max(0.0001f, rangeMax - rangeMin);
        float width = plotArea.rect.width;
        float height = plotArea.rect.height;

        for (int i = 0; i <= yAxisTicks; i++)
        {
            float t = (float)i / yAxisTicks;
            float value = Mathf.Lerp(rangeMin, rangeMax, t);
            var label = ChartDrawUtils.CreateLabel("YLabel", yAxisLayer, FormatValue(value), textColor, fontSize, font, TextAlignmentOptions.MidlineRight);
            var r = (RectTransform)label.transform;
            r.anchorMin = new Vector2(1f, t);
            r.anchorMax = new Vector2(1f, t);
            r.pivot = new Vector2(1f, 0.5f);
            r.sizeDelta = new Vector2(yAxisLayer.rect.width, fontSize + 4f);
            r.anchoredPosition = Vector2.zero;
        }

        if (showThresholdLine && useThreshold)
        {
            float ty = Mathf.Clamp01((threshold - rangeMin) / range);
            ChartDrawUtils.DrawDashedHorizontalLine(barsLayer, width, ty, thresholdLineColor);
        }

        int count = data.Count;
        if (count == 0) return;

        float totalSpacing = barSpacing * (count + 1);
        float barWidth = Mathf.Max(2f, (width - totalSpacing) / count);

        for (int i = 0; i < count; i++)
        {
            float value = data[i];
            float normalized = Mathf.Clamp01((value - rangeMin) / range);
            float barHeight = normalized * height;
            float x = barSpacing + i * (barWidth + barSpacing);

            Color color = (useThreshold && value > threshold) ? barColorAboveThreshold : barColorNormal;
            ChartDrawUtils.CreateRect("Bar", barsLayer, color, new Vector2(x, 0f), new Vector2(barWidth, barHeight), new Vector2(0f, 0f), barSprite);

            if (labels != null && i < labels.Count && !string.IsNullOrEmpty(labels[i]))
            {
                var label = ChartDrawUtils.CreateLabel("XLabel", xAxisLayer, labels[i], textColor, fontSize, font, TextAlignmentOptions.Top);
                var r = (RectTransform)label.transform;
                float centerX = x + barWidth * 0.5f;
                r.anchorMin = new Vector2(0f, 1f);
                r.anchorMax = new Vector2(0f, 1f);
                r.pivot = new Vector2(0.5f, 1f);
                r.sizeDelta = new Vector2(Mathf.Max(barWidth + barSpacing, 40f), xAxisLayer.rect.height);
                r.anchoredPosition = new Vector2(centerX, 0f);
            }
        }
    }

    void ComputeAutoRange(out float min, out float max)
    {
        min = minValue;
        if (data.Count == 0) { max = maxValue; return; }
        float dMax = data[0];
        foreach (var v in data) if (v > dMax) dMax = v;
        if (useThreshold) dMax = Mathf.Max(dMax, threshold);
        float pad = dMax * (autoRangePaddingPercent / 100f);
        max = dMax + Mathf.Max(pad, 1f);
    }

    string FormatValue(float v) => Mathf.Approximately(v, Mathf.Round(v)) ? $"{v:0}{valueSuffix}" : $"{v:0.#}{valueSuffix}";
}
