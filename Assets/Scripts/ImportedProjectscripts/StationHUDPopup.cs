// StationHUDPopup.cs
// ─────────────────────────────────────────────────────────────────────────────
// Gamified animated popup card that appears in screen-space above a station
// when the player clicks it. Shows machine stats, worker vitals, XP-style bars,
// status badges — with bounce-in + shrink-out animations.
//
// Auto-created by FactoryHUDOverlay — no manual setup needed.
// ─────────────────────────────────────────────────────────────────────────────

using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public class StationHUDPopup : MonoBehaviour
{
    // ── UI refs ────────────────────────────────────────────────────────────
    private Canvas        _canvas;
    private RectTransform _card;
    private Text          _titleText;
    private Text          _machineBadge;
    private Text          _tierBadge;
    private Text          _statusBadge;

    private Image _efficiencyBar;  private Text _efficiencyVal;
    private Image _bottleneckBar;  private Text _bottleneckVal;
    private Image _fatigueBar;     private Text _fatigueVal;
    private Image _anomalyBar;     private Text _anomalyVal;

    private Text  _rankLabel;
    private Text  _insightText;
    private Image _cardGlow;

    // state
    private int       _currentStationIdx = -1;
    private bool      _visible = false;
    private Coroutine _animRoutine;
    private Transform _worldAnchor;
    private Camera    _mainCam;

    // ── colours ────────────────────────────────────────────────────────────
    static readonly Color C_Green  = new Color(0.22f, 0.85f, 0.45f);
    static readonly Color C_Amber  = new Color(0.95f, 0.75f, 0.20f);
    static readonly Color C_Red    = new Color(0.90f, 0.25f, 0.22f);
    static readonly Color C_Blue   = new Color(0.25f, 0.60f, 0.95f);
    static readonly Color C_Panel  = new Color(0.10f, 0.11f, 0.14f, 0.97f);
    static readonly Color C_Header = new Color(0.14f, 0.16f, 0.20f, 1.00f);

    // ─────────────────────────────────────────────────────────────────────────
    public void Build(Canvas parentCanvas)
    {
        _canvas  = parentCanvas;
        _mainCam = Camera.main;
        BuildCard();
        _card.gameObject.SetActive(false);
    }

    // ─────────────────────────────────────────────────────────────────────────
    public void ShowForStation(int stationIdx, Transform worldAnchor,
        SewingStationData station, float efficiency, float bottleneckProb,
        string anomalyClass, float anomalyProb, WorkerBiometrics biometrics)
    {
        // toggle off if same station clicked again
        if (_currentStationIdx == stationIdx && _visible) { Hide(); return; }

        _currentStationIdx = stationIdx;
        _worldAnchor       = worldAnchor;
        _visible           = true;

        // ── populate ──────────────────────────────────────────────────────
        _titleText.text    = station != null ? station.stationName.ToUpper() : $"STATION {stationIdx + 1}";
        _machineBadge.text = station != null ? $"⚙ {station.machineType}" : "⚙ --";
        _tierBadge.text    = station != null ? $"★ {station.experienceTier}" : "★ --";

        bool isBad  = bottleneckProb > 0.5f;
        bool isWarn = bottleneckProb > 0.25f;
        if (isBad)       { _statusBadge.text = "⚠ BOTTLENECK"; _statusBadge.color = C_Red; }
        else if (isWarn) { _statusBadge.text = "⚡ AT RISK";    _statusBadge.color = C_Amber; }
        else             { _statusBadge.text = "✔ NOMINAL";    _statusBadge.color = C_Green; }

        SetBar(_efficiencyBar, _efficiencyVal, efficiency / 130f, $"{efficiency:F0}%", C_Blue);
        SetBar(_bottleneckBar, _bottleneckVal, bottleneckProb,
               $"{bottleneckProb:P0}", isBad ? C_Red : isWarn ? C_Amber : C_Green);

        float fatigue = 0f;
        if (station != null && station.Sensors.ContainsKey("fatigue_level"))
        {
            var ch = station.Sensors["fatigue_level"];
            fatigue = Mathf.InverseLerp(ch.min, ch.max, ch.value);
        }
        SetBar(_fatigueBar, _fatigueVal, fatigue, $"{fatigue * 100f:F0}%",
               fatigue > 0.7f ? C_Red : fatigue > 0.4f ? C_Amber : C_Green);

        SetBar(_anomalyBar, _anomalyVal, anomalyProb,
               anomalyClass == "Normal" ? $"Normal ({anomalyProb:P0})" : $"{anomalyClass} ({anomalyProb:P0})",
               anomalyClass == "Normal" ? C_Green : C_Red);

        // gamified rank
        string rank;
        if      (efficiency >= 100f) rank = "🥇 ELITE";
        else if (efficiency >= 85f)  rank = "🥈 PRO";
        else if (efficiency >= 70f)  rank = "🥉 SKILLED";
        else if (efficiency >= 55f)  rank = "🔵 DEVELOPING";
        else                          rank = "🔴 STRUGGLING";
        _rankLabel.text = rank;

        _cardGlow.color = isBad
            ? new Color(C_Red.r,   C_Red.g,   C_Red.b,   0.28f)
            : isWarn
            ? new Color(C_Amber.r, C_Amber.g, C_Amber.b, 0.22f)
            : new Color(C_Blue.r,  C_Blue.g,  C_Blue.b,  0.20f);

        _insightText.text = isBad  ? "⟶ Reduce WIP and check machine calibration." :
                            isWarn ? "⟶ Monitor fatigue. Adjust upstream feed rate." :
                                     "⟶ Running optimally. Keep it up!";

        // ── animate in ────────────────────────────────────────────────────
        _card.gameObject.SetActive(true);
        if (_animRoutine != null) StopCoroutine(_animRoutine);
        _animRoutine = StartCoroutine(BounceIn());
    }

    public void Hide()
    {
        if (!_visible) return;
        _visible           = false;
        _currentStationIdx = -1;
        if (_animRoutine != null) StopCoroutine(_animRoutine);
        _animRoutine = StartCoroutine(BounceOut());
    }

    public bool IsVisible    => _visible;
    public int  OpenStation  => _currentStationIdx;

    // ── position tracking ─────────────────────────────────────────────────
    void LateUpdate()
    {
        if (!_visible || _worldAnchor == null || _mainCam == null) return;
        Vector3 screenPos = _mainCam.WorldToScreenPoint(_worldAnchor.position + Vector3.up * 2.2f);
        if (screenPos.z < 0) { _card.gameObject.SetActive(false); return; }
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            _canvas.GetComponent<RectTransform>(), screenPos, null, out Vector2 local);
        _card.anchoredPosition = local;
    }

    // ── animations ────────────────────────────────────────────────────────
    IEnumerator BounceIn()
    {
        _card.localScale = new Vector3(0.25f, 0.25f, 1f);
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * 7f;
            float s = BounceEase(Mathf.Clamp01(t));
            _card.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
        _card.localScale = Vector3.one;
    }

    IEnumerator BounceOut()
    {
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * 9f;
            float c = Mathf.Clamp01(t);
            float s = Mathf.Lerp(1f, 0f, c * c);
            _card.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
        _card.gameObject.SetActive(false);
        _card.localScale = Vector3.one;
    }

    static float BounceEase(float t)
    {
        if (t < 0.75f) return 1f + 0.22f * Mathf.Sin(t * Mathf.PI * 2.2f) * (1f - t);
        return 1f;
    }

    void SetBar(Image fill, Text label, float t01, string txt, Color col)
    {
        t01 = Mathf.Clamp01(t01);
        fill.rectTransform.anchorMax = new Vector2(t01, fill.rectTransform.anchorMax.y);
        fill.color  = col;
        label.text  = txt;
        label.color = col;
    }

    // ─────────────────────────────────────────────────────────────────────────
    void BuildCard()
    {
        var cardGO = NewUI("HUDPopupCard", _canvas.transform);
        _card       = cardGO.GetComponent<RectTransform>();
        _card.pivot = new Vector2(0.5f, 0f);
        _card.anchorMin = _card.anchorMax = new Vector2(0.5f, 0.5f);
        _card.sizeDelta = new Vector2(270, 10); // grows with content

        // outer glow
        var glowGO = NewUI("Glow", cardGO.transform);
        var glowRT = glowGO.GetComponent<RectTransform>();
        glowRT.anchorMin = Vector2.zero; glowRT.anchorMax = Vector2.one;
        glowRT.offsetMin = new Vector2(-6, -6); glowRT.offsetMax = new Vector2(6, 6);
        _cardGlow              = glowGO.AddComponent<Image>();
        _cardGlow.color        = new Color(C_Blue.r, C_Blue.g, C_Blue.b, 0.20f);
        _cardGlow.raycastTarget = false;

        // panel bg
        cardGO.AddComponent<Image>().color = C_Panel;

        var vl = cardGO.AddComponent<VerticalLayoutGroup>();
        vl.padding  = new RectOffset(0, 0, 0, 0);
        vl.spacing  = 0;
        vl.childForceExpandWidth  = true;
        vl.childForceExpandHeight = false;
        cardGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // ── header ────────────────────────────────────────────────────────
        var hdrGO = NewUI("Header", cardGO.transform);
        hdrGO.AddComponent<Image>().color = C_Header;
        var hl = hdrGO.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(10, 10, 9, 9);
        hl.spacing = 6;
        hl.childAlignment       = TextAnchor.MiddleLeft;
        hl.childForceExpandWidth  = false;
        hl.childForceExpandHeight = true;
        hdrGO.AddComponent<LayoutElement>().minHeight = 42;

        _titleText = MakeText(hdrGO.transform, "", 15, FontStyle.Bold, Color.white);
        _titleText.GetComponent<LayoutElement>().flexibleWidth = 1f;

        _statusBadge = MakeText(hdrGO.transform, "✔ OK", 10, FontStyle.Bold, C_Green);
        _statusBadge.GetComponent<LayoutElement>().minWidth = 88;
        _statusBadge.alignment = TextAnchor.MiddleRight;

        // ── badge row ─────────────────────────────────────────────────────
        var badgeRow = NewUI("BadgeRow", cardGO.transform);
        badgeRow.AddComponent<Image>().color = new Color(0.13f, 0.15f, 0.18f, 1f);
        var br = badgeRow.AddComponent<HorizontalLayoutGroup>();
        br.padding = new RectOffset(10, 10, 5, 5);
        br.spacing = 8;
        br.childAlignment       = TextAnchor.MiddleLeft;
        br.childForceExpandWidth  = false;
        br.childForceExpandHeight = true;
        badgeRow.AddComponent<LayoutElement>().minHeight = 30;

        _machineBadge = MakeBadge(badgeRow.transform, "⚙ --", new Color(0.22f, 0.40f, 0.65f));
        _tierBadge    = MakeBadge(badgeRow.transform, "★ --", new Color(0.55f, 0.35f, 0.10f));
        _rankLabel    = MakeText(badgeRow.transform, "...", 11, FontStyle.Bold, new Color(1f, 0.82f, 0.28f));
        _rankLabel.GetComponent<LayoutElement>().flexibleWidth = 1f;
        _rankLabel.alignment = TextAnchor.MiddleRight;

        // ── stat body ─────────────────────────────────────────────────────
        var bodyGO = NewUI("Body", cardGO.transform);
        var bvl    = bodyGO.AddComponent<VerticalLayoutGroup>();
        bvl.padding = new RectOffset(10, 10, 10, 10);
        bvl.spacing = 9;
        bvl.childForceExpandWidth  = true;
        bvl.childForceExpandHeight = false;
        bodyGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        (_efficiencyBar, _efficiencyVal) = MakeStatRow(bodyGO.transform, "⚡ Efficiency");
        (_bottleneckBar, _bottleneckVal) = MakeStatRow(bodyGO.transform, "🔥 Bottleneck Risk");
        (_fatigueBar,    _fatigueVal)    = MakeStatRow(bodyGO.transform, "💤 Fatigue");
        (_anomalyBar,    _anomalyVal)    = MakeStatRow(bodyGO.transform, "🔍 Anomaly");

        // ── insight footer ────────────────────────────────────────────────
        var ftrGO = NewUI("Footer", cardGO.transform);
        ftrGO.AddComponent<Image>().color = new Color(0.08f, 0.09f, 0.12f, 1f);
        var fvl = ftrGO.AddComponent<VerticalLayoutGroup>();
        fvl.padding = new RectOffset(10, 10, 8, 8);
        fvl.childForceExpandWidth = true;
        ftrGO.AddComponent<LayoutElement>().minHeight = 42;

        _insightText = MakeText(ftrGO.transform, "", 10, FontStyle.Italic, new Color(0.75f, 0.88f, 1f));
        _insightText.horizontalOverflow = HorizontalWrapMode.Wrap;
        _insightText.verticalOverflow   = VerticalWrapMode.Overflow;
    }

    (Image bar, Text val) MakeStatRow(Transform parent, string labelStr)
    {
        var rowGO = NewUI($"Stat_{labelStr}", parent);
        var rvl   = rowGO.AddComponent<VerticalLayoutGroup>();
        rvl.spacing = 3;
        rvl.childForceExpandWidth  = true;
        rvl.childForceExpandHeight = false;
        rowGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        rowGO.AddComponent<LayoutElement>().minHeight = 36;

        var topRow = NewUI("LabelRow", rowGO.transform);
        var thl    = topRow.AddComponent<HorizontalLayoutGroup>();
        thl.childForceExpandWidth  = false;
        thl.childForceExpandHeight = true;
        topRow.AddComponent<LayoutElement>().minHeight = 16;

        var lbl = MakeText(topRow.transform, labelStr, 10, FontStyle.Normal, new Color(0.65f, 0.65f, 0.70f));
        lbl.GetComponent<LayoutElement>().flexibleWidth = 1f;
        var val = MakeText(topRow.transform, "--", 10, FontStyle.Bold, Color.white);
        val.GetComponent<LayoutElement>().minWidth = 80;
        val.alignment = TextAnchor.MiddleRight;

        var trackGO = NewUI("Track", rowGO.transform);
        trackGO.AddComponent<Image>().color = new Color(0.22f, 0.22f, 0.26f);
        trackGO.AddComponent<LayoutElement>().minHeight = 11;

        var fillGO = NewUI("Fill", trackGO.transform);
        var fillRT  = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0, 0);
        fillRT.anchorMax = new Vector2(0, 1);
        fillRT.offsetMin = fillRT.offsetMax = Vector2.zero;
        var fillImg = fillGO.AddComponent<Image>();
        fillImg.color        = C_Green;
        fillImg.raycastTarget = false;

        return (fillImg, val);
    }

    Text MakeBadge(Transform parent, string txt, Color bg)
    {
        var go = NewUI("Badge", parent);
        go.AddComponent<Image>().color = bg;
        go.AddComponent<LayoutElement>().minWidth = 68;
        var inner = NewUI("Inner", go.transform);
        var irt   = inner.GetComponent<RectTransform>();
        irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one;
        irt.offsetMin = new Vector2(5, 2); irt.offsetMax = new Vector2(-5, -2);
        var t = inner.AddComponent<Text>();
        t.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize  = 10;
        t.fontStyle = FontStyle.Bold;
        t.color     = Color.white;
        t.text      = txt;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow   = VerticalWrapMode.Overflow;
        return t;
    }

    GameObject NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    Text MakeText(Transform parent, string content, int size, FontStyle style, Color col)
    {
        var go = NewUI("Text", parent);
        go.AddComponent<LayoutElement>();
        var t = go.AddComponent<Text>();
        t.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize  = size;
        t.fontStyle = style;
        t.color     = col;
        t.text      = content;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow   = VerticalWrapMode.Overflow;
        return t;
    }
}
