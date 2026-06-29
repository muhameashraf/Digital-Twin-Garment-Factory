// BottleneckHistoryChart.cs — live line chart, zero external dependencies
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class BottleneckHistoryChart : MonoBehaviour
{
    [Header("Settings")]
    public int   historySeconds  = 60;
    public float updateInterval  = 1f;
    public int   chartHeight     = 130;

    private FactoryManager          _fm;
    private List<SewingStationData> _stations;
    private List<Queue<float>>      _histories;
    private float                   _timer;
    private bool                    _built;
    private RectTransform           _chartArea;
    private readonly List<List<Image>> _segs = new List<List<Image>>();
    private Text _titleText;

    static readonly Color[] Colors = {
        new Color(.30f,.70f,1.00f), new Color(.95f,.70f,.15f),
        new Color(.35f,.88f,.45f),  new Color(.90f,.35f,.35f),
        new Color(.75f,.45f,.95f),  new Color(.30f,.88f,.85f),
    };

    void Start()
    {
        _fm = FindAnyObjectByType<FactoryManager>();
        if (_fm == null) { enabled = false; return; }
        Invoke(nameof(LateInit), 1.2f);
    }

    void LateInit()
    {
        var fi = typeof(FactoryManager).GetField("_stations",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (fi == null) { enabled = false; return; }

        _stations = fi.GetValue(_fm) as List<SewingStationData>;
        if (_stations == null || _stations.Count == 0) { enabled = false; return; }

        _histories = new List<Queue<float>>();
        for (int i = 0; i < _stations.Count; i++) _histories.Add(new Queue<float>());

        BuildChartUI();
        _built = true;
    }

    void Update()
    {
        if (!_built) return;
        _timer += Time.deltaTime;
        if (_timer >= updateInterval) { _timer = 0f; SampleAndRedraw(); }
    }

    void SampleAndRedraw()
    {
        for (int i = 0; i < _stations.Count; i++)
        {
            _histories[i].Enqueue(_stations[i].LastBottleneckProbability);
            while (_histories[i].Count > historySeconds) _histories[i].Dequeue();
        }
        RedrawLines();
    }

    void RedrawLines()
    {
        if (_chartArea == null) return;
        _chartArea.ForceUpdateRectTransforms();
        float W = _chartArea.rect.width;
        float H = _chartArea.rect.height;
        if (W <= 1f || H <= 1f) return;

        int maxPts = Mathf.Max(historySeconds - 1, 1);

        for (int si = 0; si < _stations.Count; si++)
        {
            var hist = new List<float>(_histories[si]);
            var pool = _segs[si];
            int need = Mathf.Max(0, hist.Count - 1);

            while (pool.Count < need) pool.Add(MakeSeg(si));
            for (int s = 0; s < pool.Count; s++) pool[s].gameObject.SetActive(s < need);

            for (int s = 0; s < need; s++)
            {
                float x0 = (float)s       / maxPts * W;
                float x1 = (float)(s + 1) / maxPts * W;
                float y0 = hist[s]       * H;
                float y1 = hist[s + 1]   * H;

                var rt = pool[s].rectTransform;
                rt.anchoredPosition = new Vector2(
                    (x0 + x1) * 0.5f - W * 0.5f,
                    (y0 + y1) * 0.5f - H * 0.5f);
                float len = Mathf.Sqrt((x1-x0)*(x1-x0) + (y1-y0)*(y1-y0));
                rt.sizeDelta = new Vector2(Mathf.Max(len, 1f), 2.5f);
                rt.localRotation = Quaternion.Euler(0f, 0f,
                    Mathf.Atan2(y1 - y0, x1 - x0) * Mathf.Rad2Deg);
            }
        }

        if (_titleText != null)
            _titleText.text = $"Bottleneck probability — last {historySeconds}s  (red = 50% threshold)";
    }

    Image MakeSeg(int si)
    {
        var go = new GameObject($"S{si}", typeof(RectTransform));
        go.transform.SetParent(_chartArea, false);
        var img = go.AddComponent<Image>();
        img.color = Colors[si % Colors.Length];
        // pivot at centre so rotation works correctly
        go.GetComponent<RectTransform>().pivot = new Vector2(0.5f, 0.5f);
        return img;
    }

    void BuildChartUI()
    {
        var canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return;
        var content = FindDeep(canvas.transform, "Content") ?? canvas.transform;

        // Panel
        var panel = UI("BNChart", content);
        panel.AddComponent<Image>().color = new Color(.10f,.10f,.13f);
        var vl = panel.AddComponent<VerticalLayoutGroup>();
        vl.padding = new RectOffset(12,12,10,10); vl.spacing = 6;
        vl.childForceExpandWidth = true; vl.childForceExpandHeight = false;
        panel.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Title
        var tGO = UI("Title", panel.transform);
        tGO.AddComponent<LayoutElement>().minHeight = 22;
        _titleText = Txt(tGO, $"Bottleneck probability — last {historySeconds}s", 13, FontStyle.Bold);
        _titleText.color = new Color(.70f,.85f,1f);

        // Body row
        var row = UI("Row", panel.transform);
        var hl = row.AddComponent<HorizontalLayoutGroup>();
        hl.spacing = 4; hl.childForceExpandWidth = false;
        row.AddComponent<LayoutElement>().minHeight = chartHeight + 4;

        // Y axis labels
        var yAxis = UI("Y", row.transform);
        yAxis.AddComponent<LayoutElement>().minWidth = 34;
        yAxis.AddComponent<LayoutElement>().minHeight = chartHeight;
        var yv = yAxis.AddComponent<VerticalLayoutGroup>();
        yv.childForceExpandWidth = true; yv.childForceExpandHeight = false;
        foreach (var lbl in new[]{ "100%","75%","50%","25%","0%" })
        {
            var g = UI("YL", yAxis.transform);
            g.AddComponent<LayoutElement>().flexibleHeight = 1f;
            var t = Txt(g, lbl, 9, FontStyle.Normal);
            t.alignment = TextAnchor.UpperRight;
            t.color = new Color(.55f,.55f,.60f);
        }

        // Chart area
        var cGO = UI("Area", row.transform);
        cGO.AddComponent<LayoutElement>().flexibleWidth = 1f;
        cGO.AddComponent<LayoutElement>().minHeight = chartHeight;
        cGO.AddComponent<Image>().color = new Color(.08f,.08f,.10f);
        _chartArea = cGO.GetComponent<RectTransform>();

        // Grid
        foreach (float f in new[]{ .25f,.50f,.75f }) GridLine(cGO.transform, f, new Color(1,1,1,.07f));
        GridLine(cGO.transform, .50f, new Color(1f,.35f,.35f,.55f)); // threshold

        for (int i = 0; i < _stations.Count; i++) _segs.Add(new List<Image>());

        // Legend
        var leg = UI("Legend", panel.transform);
        leg.AddComponent<LayoutElement>().minHeight = 18;
        var ll = leg.AddComponent<HorizontalLayoutGroup>();
        ll.spacing = 14; ll.childForceExpandWidth = false;
        for (int i = 0; i < _stations.Count; i++)
        {
            var dot = UI($"D{i}", leg.transform);
            dot.AddComponent<Image>().color = Colors[i % Colors.Length];
            dot.AddComponent<LayoutElement>().minWidth = 10;
            dot.AddComponent<LayoutElement>().minHeight = 10;
            var lGO = UI($"L{i}", leg.transform);
            lGO.AddComponent<LayoutElement>().minHeight = 14;
            Txt(lGO, _stations[i].stationName, 10, FontStyle.Normal).color = Colors[i % Colors.Length];
        }
    }

    static void GridLine(Transform p, float anchor, Color col)
    {
        var g = new GameObject("G", typeof(RectTransform));
        g.transform.SetParent(p, false);
        var rt = g.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0, anchor); rt.anchorMax = new Vector2(1, anchor);
        rt.sizeDelta = new Vector2(0, 1); rt.anchoredPosition = Vector2.zero;
        g.AddComponent<Image>().color = col;
    }

    static GameObject UI(string n, Transform p)
    {
        var go = new GameObject(n, typeof(RectTransform));
        go.transform.SetParent(p, false);
        return go;
    }

    static Text Txt(GameObject go, string s, int sz, FontStyle fs)
    {
        var t = go.AddComponent<Text>();
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = sz; t.fontStyle = fs; t.color = Color.white;
        t.text = s; t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    static Transform FindDeep(Transform t, string name)
    {
        foreach (Transform c in t)
        {
            if (c.name == name) return c;
            var r = FindDeep(c, name);
            if (r != null) return r;
        }
        return null;
    }
}
