using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Small drawing helpers shared by chart components. Everything here builds
/// plain UI.Image / TMP_Text elements at runtime so charts don't need any
/// external prefabs - drop the chart component on a RectTransform and it
/// builds its own visuals.
/// </summary>
public static class ChartDrawUtils
{
    public static Image CreateImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    /// <summary>Creates a rect anchored to the bottom-left of its parent, positioned/sized in pixels.</summary>
    public static Image CreateRect(string name, Transform parent, Color color, Vector2 anchoredPos, Vector2 size, Vector2 pivot, Sprite sprite = null)
    {
        var img = CreateImage(name, parent, color);
        if (sprite != null)
        {
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
        }
        var r = img.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.zero;
        r.pivot = pivot;
        r.sizeDelta = size;
        r.anchoredPosition = anchoredPos;
        return img;
    }

    /// <summary>Thin rotated rectangle connecting two points in the parent's local space.</summary>
    public static Image CreateLineSegment(Transform parent, Vector2 from, Vector2 to, Color color, float thickness)
    {
        var img = CreateImage("Segment", parent, color);
        var r = img.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.zero;
        r.pivot = new Vector2(0f, 0.5f);
        Vector2 diff = to - from;
        float length = Mathf.Max(diff.magnitude, 0.01f);
        r.sizeDelta = new Vector2(length, thickness);
        r.anchoredPosition = from;
        r.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg);
        return img;
    }

    public static Image CreatePoint(Transform parent, Vector2 pos, Color color, float size)
    {
        return CreateRect("Point", parent, color, pos, new Vector2(size, size), new Vector2(0.5f, 0.5f));
    }

    /// <summary>Full-width solid line at a normalized (0-1) height within the parent rect.</summary>
    public static void DrawSolidHorizontalLine(Transform parent, float normalizedY, Color color, float thickness)
    {
        var img = CreateImage("BaselineLine", parent, color);
        var r = img.rectTransform;
        r.anchorMin = new Vector2(0f, normalizedY);
        r.anchorMax = new Vector2(1f, normalizedY);
        r.pivot = new Vector2(0.5f, 0.5f);
        r.sizeDelta = new Vector2(0f, thickness);
        r.anchoredPosition = Vector2.zero;
    }

    /// <summary>Dashed horizontal line (used for target/threshold markers).</summary>
    public static void DrawDashedHorizontalLine(Transform parent, float width, float normalizedY, Color color, float thickness = 2f, float dashLength = 8f, float gapLength = 5f)
    {
        int dashCount = Mathf.Max(1, Mathf.FloorToInt(width / (dashLength + gapLength)));
        for (int i = 0; i < dashCount; i++)
        {
            var img = CreateImage("Dash", parent, color);
            var r = img.rectTransform;
            r.anchorMin = new Vector2(0f, normalizedY);
            r.anchorMax = new Vector2(0f, normalizedY);
            r.pivot = new Vector2(0f, 0.5f);
            r.sizeDelta = new Vector2(dashLength, thickness);
            r.anchoredPosition = new Vector2(i * (dashLength + gapLength), 0f);
        }
    }

    public static TMP_Text CreateLabel(string name, Transform parent, string text, Color color, float fontSize, TMP_FontAsset font, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.color = color;
        tmp.fontSize = fontSize;
        tmp.alignment = align;
        tmp.raycastTarget = false;
        tmp.enableAutoSizing = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;
        if (font != null) tmp.font = font;
        return tmp;
    }

    public static void StretchFull(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
        r.pivot = new Vector2(0.5f, 0.5f);
    }

    public static void ClearChildren(Transform parent)
    {
        if (parent == null) return;
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            var child = parent.GetChild(i).gameObject;
            if (Application.isPlaying) Object.Destroy(child);
            else Object.DestroyImmediate(child);
        }
    }



    /// <summary>Full-stretch rect with pixel padding (left, bottom, right, top).</summary>
    public static void AnchorStretch(RectTransform r, float left, float bottom, float right, float top)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(left, bottom);
        r.offsetMax = new Vector2(-right, -top);
    }

    /// <summary>Full-width strip pinned to the top, `height` px tall, starting `distanceFromTop` px below the top edge.</summary>
    public static void AnchorTopStrip(RectTransform r, float distanceFromTop, float height, float leftInset, float rightInset)
    {
        r.anchorMin = new Vector2(0f, 1f);
        r.anchorMax = new Vector2(1f, 1f);
        r.offsetMax = new Vector2(-rightInset, -distanceFromTop);
        r.offsetMin = new Vector2(leftInset, -(distanceFromTop + height));
    }

    /// <summary>Full-width strip pinned to the bottom, spanning y in [distanceFromBottom, distanceFromBottom+height].</summary>
    public static void AnchorBottomStrip(RectTransform r, float distanceFromBottom, float height, float leftInset, float rightInset)
    {
        r.anchorMin = new Vector2(0f, 0f);
        r.anchorMax = new Vector2(1f, 0f);
        r.offsetMin = new Vector2(leftInset, distanceFromBottom);
        r.offsetMax = new Vector2(-rightInset, distanceFromBottom + height);
    }

    /// <summary>Full-height column pinned to the left, starting `distanceFromLeft` px from the left edge, `width` px wide.</summary>
    public static void AnchorLeftColumn(RectTransform r, float distanceFromLeft, float width, float bottomInset, float topInset)
    {
        r.anchorMin = new Vector2(0f, 0f);
        r.anchorMax = new Vector2(0f, 1f);
        r.offsetMin = new Vector2(distanceFromLeft, bottomInset);
        r.offsetMax = new Vector2(distanceFromLeft + width, -topInset);
    }

    /// <summary>Builds a swatch+label legend entry, auto-sized via LayoutElement inside a HorizontalLayoutGroup.</summary>
    public static RectTransform CreateLegendItem(Transform parent, string label, Color swatchColor, Vector2 swatchSize, Color textColor, float fontSize, TMP_FontAsset font)
    {
        var item = new GameObject("LegendItem", typeof(RectTransform)).GetComponent<RectTransform>();
        item.SetParent(parent, false);
        var hlg = item.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 6f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;
        item.gameObject.AddComponent<LayoutElement>();

        var swatch = CreateImage("Swatch", item, swatchColor);
        swatch.rectTransform.sizeDelta = swatchSize;
        var swatchLE = swatch.gameObject.AddComponent<LayoutElement>();
        swatchLE.preferredWidth = swatchSize.x;
        swatchLE.preferredHeight = swatchSize.y;

        var text = CreateLabel("Label", item, label, textColor, fontSize, font, TextAlignmentOptions.MidlineLeft);
        text.ForceMeshUpdate();
        var textLE = text.gameObject.AddComponent<LayoutElement>();
        textLE.preferredWidth = text.preferredWidth;
        textLE.preferredHeight = fontSize + 4f;

        return item;
    }

    /// <summary>Creates a label rotated 90 degrees (for vertical Y-axis titles).</summary>
    public static TMP_Text CreateRotatedLabel(string name, Transform parent, string text, Color color, float fontSize, TMP_FontAsset font)
    {
        var label = CreateLabel(name, parent, text, color, fontSize, font, TextAlignmentOptions.Center);
        label.rectTransform.localEulerAngles = new Vector3(0f, 0f, 90f);
        return label;
    }
}
