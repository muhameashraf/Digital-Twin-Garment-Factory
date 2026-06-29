using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Flat background + evenly spaced grid lines for a chart's plot area.
/// UILineChart / UIColumnChart add and configure this on their plot area
/// automatically - you normally don't add this manually.
/// </summary>
[RequireComponent(typeof(RectTransform))]
[RequireComponent(typeof(Image))]
[ExecuteAlways]
public class ChartGridRenderer : MonoBehaviour
{
    [Header("Grid")]
    [SerializeField] private Color backgroundColor = new Color(0.07f, 0.10f, 0.14f, 1f);
    [SerializeField] private Color gridLineColor = new Color(1f, 1f, 1f, 0.08f);
    [Tooltip("Number of grid divisions (creates this many + 1 horizontal lines).")]
    [SerializeField] private int horizontalLines = 4;
    [Tooltip("Number of vertical grid divisions. 0 disables vertical lines.")]
    [SerializeField] private int verticalLines = 0;
    [SerializeField] private float lineThickness = 1f;

    private Image background;
    private RectTransform gridContainer;

    public int HorizontalLines
    {
        get => horizontalLines;
        set { horizontalLines = Mathf.Max(0, value); Rebuild(); }
    }

    public int VerticalLines
    {
        get => verticalLines;
        set { verticalLines = Mathf.Max(0, value); Rebuild(); }
    }

    void Awake()
    {
        background = GetComponent<Image>();
        EnsureGridContainer();
    }

    void EnsureGridContainer()
    {
        if (gridContainer != null) return;
        var go = new GameObject("GridLines", typeof(RectTransform));
        gridContainer = go.GetComponent<RectTransform>();
        gridContainer.SetParent(transform, false);
        ChartDrawUtils.StretchFull(gridContainer);
        gridContainer.SetAsFirstSibling();
        Rebuild();
    }

    /// <summary>Updates background + grid line colors and rebuilds the grid.</summary>
    public void SetColors(Color background, Color gridLine)
    {
        backgroundColor = background;
        gridLineColor = gridLine;
        if (this.background == null) this.background = GetComponent<Image>();
        this.background.color = backgroundColor;
        Rebuild();
    }

    public void Rebuild()
    {
        EnsureGridContainer();
        if (background == null) background = GetComponent<Image>();
        background.color = backgroundColor;

        ChartDrawUtils.ClearChildren(gridContainer);

        for (int i = 0; i <= horizontalLines; i++)
        {
            float t = horizontalLines == 0 ? 0f : (float)i / horizontalLines;
            CreateLine(true, t);
        }

        for (int i = 0; verticalLines > 0 && i <= verticalLines; i++)
        {
            float t = (float)i / verticalLines;
            CreateLine(false, t);
        }
    }

    void CreateLine(bool horizontal, float t)
    {
        var img = ChartDrawUtils.CreateImage(horizontal ? "HLine" : "VLine", gridContainer, gridLineColor);
        var r = img.rectTransform;
        if (horizontal)
        {
            r.anchorMin = new Vector2(0f, t);
            r.anchorMax = new Vector2(1f, t);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(0f, lineThickness);
        }
        else
        {
            r.anchorMin = new Vector2(t, 0f);
            r.anchorMax = new Vector2(t, 1f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(lineThickness, 0f);
        }
        r.anchoredPosition = Vector2.zero;
    }
}
