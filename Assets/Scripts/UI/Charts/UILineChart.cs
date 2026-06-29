using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>Shared horizontal alignment for chart title / legend rows.</summary>
public enum ChartHAlign { Left, Center, Right }


/// <summary>
/// Self-building line chart for UI Canvas: title, legend, current-value line
/// with point markers, optional dashed "target" line, background grid, and
/// X/Y axis tick labels + axis titles - matching the dashboard mockup's
/// "line efficiency vs target" panel.
///
/// Fully reusable: SetData/SetRange/SetTitle/SetAxisTitles/SetValueSuffix/
/// SetColors all work for any metric (efficiency %, throughput, temperature,
/// etc.) - just call them after dropping this component on any RectTransform.
///
/// Starts empty: with no data it draws the grid + target line + a flat
/// baseline at minValue ("init with 0"). Call SetData/AddPoint to update -
/// they redraw immediately. [ExecuteAlways] + OnValidate also make every
/// Inspector field update live in the Editor without entering Play mode, so
/// the chart's generated hierarchy is visible/saved directly in the Canvas.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(RectTransform))]
public class UILineChart : MonoBehaviour
{
    [Header("Title")]
    [SerializeField] private bool showTitle = true;
    [SerializeField] private string chartTitle = "Line efficiency vs target";
    [SerializeField] private ChartHAlign titleAlign = ChartHAlign.Left;
    [SerializeField] private float titleFontSize = 16f;
    [SerializeField] private float titleHeight = 26f;

    [Header("Legend")]
    [SerializeField] private bool showLegend = true;
    [SerializeField] private ChartHAlign legendAlign = ChartHAlign.Left;
    [SerializeField] private string currentSeriesLabel = "Current";
    [SerializeField] private string targetSeriesLabel = "Target";
    [SerializeField] private float legendHeight = 22f;
    [Tooltip("Horizontal gap between legend items.")]
    [SerializeField] private float legendItemSpacing = 16f;

    [Header("Axis range")]
    [SerializeField] private float minValue = 0f;
    [SerializeField] private float maxValue = 100f;
    [Tooltip("When enabled, min/max are computed from the data (and target) plus padding instead of the fixed values above.")]
    [SerializeField] private bool autoRangeY = false;
    [SerializeField] private float autoRangePaddingPercent = 10f;
    [SerializeField] private int yAxisTicks = 4;
    [SerializeField] private string valueSuffix = "%";

    [Header("Axis titles")]
    [SerializeField] private bool showAxisTitles = true;
    [SerializeField] private string xAxisTitle = "Time";
    [SerializeField] private string yAxisTitle = "Efficiency";
    [SerializeField] private float xAxisTitleHeight = 18f;
    [SerializeField] private float yAxisTitleWidth = 18f;

    [Header("Target line")]
    [SerializeField] private bool showTargetLine = true;
    [SerializeField] private float targetValue = 90f;

    [Header("Colors")]
    [SerializeField] private Color lineColor = new Color(0.114f, 0.620f, 0.459f);
    [SerializeField] private Color pointColor = new Color(0.114f, 0.620f, 0.459f);
    [SerializeField] private Color targetLineColor = new Color(0.533f, 0.529f, 0.502f);
    [SerializeField] private Color backgroundColor = new Color(0.07f, 0.10f, 0.14f, 1f);
    [SerializeField] private Color gridColor = new Color(1f, 1f, 1f, 0.08f);
    [SerializeField] private Color textColor = new Color(0.85f, 0.85f, 0.85f, 1f);

    [Header("Style")]
    [SerializeField] private float lineThickness = 3f;
    [SerializeField] private float pointSize = 8f;
    [SerializeField] private float leftAxisWidth = 38f;
    [SerializeField] private float bottomAxisHeight = 20f;
    [SerializeField] private float fontSize = 12f;
    [Tooltip("Outer padding applied around the entire chart, inside this RectTransform.")]
    [SerializeField] private float outerPadding = 8f;
    [SerializeField] private TMP_FontAsset font;

    RectTransform contentRoot, plotArea, drawLayer, yAxisLayer, xAxisLayer;
    ChartGridRenderer grid;

    readonly List<float> data = new List<float>();
    List<string> xLabels;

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

    /// <summary>Clears all data and redraws as the empty/zero state.</summary>
    public void Init()
    {
        data.Clear();
        xLabels = null;
        Redraw();
    }

    public void SetRange(float min, float max)
    {
        minValue = min;
        maxValue = max;
        autoRangeY = false;
        Redraw();
    }

    /// <summary>Auto-computes the Y range from the data (and target, if shown) plus padding.</summary>
    public void SetAutoRange(bool enabled, float paddingPercent = 10f)
    {
        autoRangeY = enabled;
        autoRangePaddingPercent = paddingPercent;
        Redraw();
    }

    public void SetTarget(float value, bool show = true)
    {
        targetValue = value;
        showTargetLine = show;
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

    public void SetSeriesLabels(string current, string target)
    {
        currentSeriesLabel = current;
        targetSeriesLabel = target;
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

    /// <summary>Replaces all data points (and optional X-axis labels) and redraws.</summary>
    public void SetData(IList<float> values, IList<string> labels = null)
    {
        data.Clear();
        if (values != null) data.AddRange(values);
        xLabels = labels != null ? new List<string>(labels) : null;
        Redraw();
    }

    /// <summary>Appends one live sample. If maxPoints &gt; 0, older points are dropped (rolling window).</summary>
    public void AddPoint(float value, string label = null, int maxPoints = 0)
    {
        data.Add(value);
        xLabels ??= new List<string>();
        while (xLabels.Count < data.Count - 1) xLabels.Add(string.Empty);
        xLabels.Add(label ?? string.Empty);

        if (maxPoints > 0)
        {
            while (data.Count > maxPoints) data.RemoveAt(0);
            while (xLabels.Count > maxPoints) xLabels.RemoveAt(0);
        }
        Redraw();
    }

    public void SetColors(Color line, Color point, Color target, Color background, Color gridLine, Color text)
    {
        lineColor = line;
        pointColor = point;
        targetLineColor = target;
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
        var text = r.GetComponent<TMP_Text>();
        if (text != null)
        {
            text.alignment = align switch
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
        // Prefab Assets on disk (Prefab Mode isolation, or selecting the asset
        // in the Project window) disallow DestroyImmediate/SetParent on their
        // contents. Skip rebuilding there - it still rebuilds normally once
        // this is an instance in a scene, or in Play mode.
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
            ChartDrawUtils.CreateLegendItem(legendLayer, currentSeriesLabel, lineColor, new Vector2(10f, 10f), textColor, fontSize, font);
            if (showTargetLine)
                ChartDrawUtils.CreateLegendItem(legendLayer, targetSeriesLabel, targetLineColor, new Vector2(14f, 2f), textColor, fontSize, font);
            ApplyHAlign(legendLayer, legendAlign);
        }

        plotArea = new GameObject("PlotArea", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        plotArea.SetParent(contentRoot, false);
        ChartDrawUtils.AnchorStretch(plotArea, leftTotal, bottomTotal, 0f, topTotal);

        grid = plotArea.gameObject.AddComponent<ChartGridRenderer>();
        grid.SetColors(backgroundColor, gridColor);
        grid.HorizontalLines = yAxisTicks;

        drawLayer = new GameObject("DrawLayer", typeof(RectTransform)).GetComponent<RectTransform>();
        drawLayer.SetParent(plotArea, false);
        ChartDrawUtils.StretchFull(drawLayer);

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

    /// <summary>Repaints chart content (grid lines, line/points, axis tick labels) without rebuilding the layout layers.</summary>
    void Redraw()
    {
        if (plotArea == null) { Rebuild(); return; }
        Canvas.ForceUpdateCanvases();

        ChartDrawUtils.ClearChildren(drawLayer);
        ChartDrawUtils.ClearChildren(yAxisLayer);
        ChartDrawUtils.ClearChildren(xAxisLayer);

        float rangeMin = minValue, rangeMax = maxValue;
        if (autoRangeY) ComputeAutoRange(out rangeMin, out rangeMax);
        float range = Mathf.Max(0.0001f, rangeMax - rangeMin);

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

        float width = plotArea.rect.width;
        float height = plotArea.rect.height;

        if (showTargetLine)
        {
            float ty = Mathf.Clamp01((targetValue - rangeMin) / range);
            ChartDrawUtils.DrawDashedHorizontalLine(drawLayer, width, ty, targetLineColor);
        }

        int count = data.Count;
        if (count == 0)
        {
            float by = Mathf.Clamp01((0f - rangeMin) / range);
            ChartDrawUtils.DrawSolidHorizontalLine(drawLayer, by, lineColor, lineThickness);
            return;
        }

        var points = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            float x = count == 1 ? 0f : (float)i / (count - 1);
            float y = Mathf.Clamp01((data[i] - rangeMin) / range);
            points[i] = new Vector2(x * width, y * height);
        }

        for (int i = 1; i < count; i++)
            ChartDrawUtils.CreateLineSegment(drawLayer, points[i - 1], points[i], lineColor, lineThickness);
        for (int i = 0; i < count; i++)
            ChartDrawUtils.CreatePoint(drawLayer, points[i], pointColor, pointSize);

        if (xLabels != null)
        {
            for (int i = 0; i < count && i < xLabels.Count; i++)
            {
                if (string.IsNullOrEmpty(xLabels[i])) continue;
                float x = count == 1 ? 0f : (float)i / (count - 1);
                var label = ChartDrawUtils.CreateLabel("XLabel", xAxisLayer, xLabels[i], textColor, fontSize, font, TextAlignmentOptions.Top);
                var r = (RectTransform)label.transform;
                r.anchorMin = new Vector2(x, 1f);
                r.anchorMax = new Vector2(x, 1f);
                r.pivot = new Vector2(0.5f, 1f);
                r.sizeDelta = new Vector2(60f, xAxisLayer.rect.height);
                r.anchoredPosition = Vector2.zero;
            }
        }
    }

    void ComputeAutoRange(out float min, out float max)
    {
        if (data.Count == 0) { min = minValue; max = maxValue; return; }
        float dMin = data[0], dMax = data[0];
        foreach (var v in data) { if (v < dMin) dMin = v; if (v > dMax) dMax = v; }
        if (showTargetLine) { dMin = Mathf.Min(dMin, targetValue); dMax = Mathf.Max(dMax, targetValue); }
        float span = dMax - dMin;
        float pad = span > 0f ? span * (autoRangePaddingPercent / 100f) : Mathf.Max(1f, Mathf.Abs(dMax) * 0.1f);
        min = dMin - pad;
        max = dMax + pad;
    }

    string FormatValue(float v) => Mathf.Approximately(v, Mathf.Round(v)) ? $"{v:0}{valueSuffix}" : $"{v:0.#}{valueSuffix}";
}
