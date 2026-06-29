// FactoryHUDOverlay.cs
// ─────────────────────────────────────────────────────────────────────────────
// Gamified HUD on top of the 3D factory floor:
//   • Top bar: Factory Score ⭐, line throughput, circular health ring
//   • Bottom strip: one clickable mini-card per station
//   • Animated alert banner on bottleneck detection
//   • Manages the shared StationHUDPopup
// ─────────────────────────────────────────────────────────────────────────────

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class FactoryHUDOverlay : MonoBehaviour
{
    [Header("References (auto-found if empty)")]
    public FactoryManager factoryManager;

    // ── runtime ────────────────────────────────────────────────────────────
    private Canvas          _canvas;
    private StationHUDPopup _popup;

    // top bar
    private Text  _scoreText;
    private Text  _throughputText;
    private Text  _healthText;
    private Image _healthRingFill;

    // mini-cards
    private List<MiniCard>  _miniCards    = new List<MiniCard>();
    private List<Transform> _worldAnchors = new List<Transform>();

    // alert banner
    private GameObject _alertBanner;
    private Text       _alertText;
    private Coroutine  _alertRoutine;

    // poll
    private float _pollTimer = 0f;

    // cached data mirrors from FactoryManager
    private float[]  _efficiencies    = new float[0];
    private float[]  _bottleneckProbs = new float[0];
    private string[] _anomalyClasses  = new string[0];
    private float[]  _anomalyProbs    = new float[0];
    private int      _primaryBK       = -1;

    // ── colours ────────────────────────────────────────────────────────────
    static readonly Color C_Dark   = new Color(0.07f, 0.08f, 0.10f, 0.92f);
    static readonly Color C_Header = new Color(0.10f, 0.12f, 0.16f, 0.95f);
    static readonly Color C_Green  = new Color(0.22f, 0.85f, 0.45f);
    static readonly Color C_Amber  = new Color(0.95f, 0.75f, 0.20f);
    static readonly Color C_Red    = new Color(0.90f, 0.25f, 0.22f);
    static readonly Color C_Blue   = new Color(0.25f, 0.60f, 0.95f);
    static readonly Color C_Gold   = new Color(1.00f, 0.82f, 0.28f);

    // ─────────────────────────────────────────────────────────────────────────
    void Start()
    {
        if (factoryManager == null)
            factoryManager = FindAnyObjectByType<FactoryManager>();

        BuildCanvas();

        // discover Station_1 … Station_6 world anchors
        for (int i = 0; i < 6; i++)
        {
            var go = GameObject.Find($"Station_{i + 1}");
            _worldAnchors.Add(go != null ? go.transform : null);
        }

        int count = factoryManager != null ? factoryManager.stationCount : 6;
        BuildBottomStrip(count);

        // shared popup (screen-space over the 3D canvas)
        var popupGO = new GameObject("StationHUDPopup");
        _popup = popupGO.AddComponent<StationHUDPopup>();
        _popup.Build(_canvas);
    }

    void Update()
    {
        _pollTimer += Time.deltaTime;
        if (_pollTimer >= 1f)
        {
            _pollTimer = 0f;
            PollFactoryManager();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    void PollFactoryManager()
    {
        if (factoryManager == null) return;

        _efficiencies    = factoryManager.LastPredictedEfficiencies;
        _bottleneckProbs = factoryManager.LastBottleneckProbs;
        _anomalyClasses  = factoryManager.LastAnomalyClasses;
        _anomalyProbs    = factoryManager.LastAnomalyProbs;
        _primaryBK       = factoryManager.CurrentBottleneckIndex;

        if (_efficiencies == null || _efficiencies.Length == 0) return;
        RefreshHUD();
    }

    // ─────────────────────────────────────────────────────────────────────────
    public void RefreshHUD()
    {
        if (_efficiencies == null || _efficiencies.Length == 0) return;

        // Factory Score
        float avgEff = 0f;
        foreach (var e in _efficiencies) avgEff += e;
        avgEff /= _efficiencies.Length;

        float maxBK = 0f;
        foreach (var p in _bottleneckProbs) if (p > maxBK) maxBK = p;

        float score = Mathf.Clamp(avgEff * 7f - maxBK * 300f, 0f, 1000f);
        _scoreText.text  = $"⭐ {score:F0}";
        _scoreText.color = score > 700f ? C_Gold : score > 400f ? C_Amber : C_Red;

        // Health ring
        float health = Mathf.Clamp01(avgEff / 100f - maxBK * 0.5f);
        _healthRingFill.fillAmount = health;
        _healthRingFill.color      = health > 0.7f ? C_Green : health > 0.4f ? C_Amber : C_Red;
        _healthText.text           = $"{health * 100f:F0}%";

        // Throughput
        float tp = factoryManager != null ? factoryManager.LineThroughputUnitsPerHr : 0f;
        _throughputText.text = $"📦 {tp:F0} u/hr";

        // Mini-cards
        for (int i = 0; i < _miniCards.Count && i < _efficiencies.Length; i++)
            UpdateMiniCard(i);

        // Alert
        if (_primaryBK >= 0 && maxBK > 0.5f)
        {
            string sn = (_primaryBK < (_efficiencies?.Length ?? 0)) ? $"Station {_primaryBK + 1}" : "a station";
            TriggerAlert($"⚠  {sn} is the active BOTTLENECK  —  {maxBK:P0} risk");
        }
    }

    void UpdateMiniCard(int i)
    {
        var card  = _miniCards[i];
        float eff  = i < _efficiencies.Length    ? _efficiencies[i]    : 0f;
        float bprob = i < _bottleneckProbs.Length ? _bottleneckProbs[i] : 0f;
        bool isBad  = bprob > 0.5f;
        bool isWarn = bprob > 0.25f;

        card.effBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(eff / 130f), 1f);
        card.effBar.color = eff >= 80f ? C_Green : eff >= 60f ? C_Amber : C_Red;
        card.effLabel.text = $"{eff:F0}%";

        card.statusOrb.color = isBad ? C_Red : isWarn ? C_Amber : C_Green;

        card.bkBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(bprob), 1f);
        card.bkBar.color = isBad ? C_Red : isWarn ? C_Amber : C_Green;

        string ac = (_anomalyClasses != null && i < _anomalyClasses.Length) ? _anomalyClasses[i] : "Normal";
        card.anomalyLabel.text  = ac == "Normal" ? "✔" : "⚠";
        card.anomalyLabel.color = ac == "Normal" ? C_Green : C_Red;

        // flash bg red when bottleneck
        card.bg.color = isBad
            ? Color.Lerp(new Color(0.20f, 0.07f, 0.07f, 0.95f), C_Dark, Mathf.PingPong(Time.time * 2f, 1f))
            : C_Dark;
    }

    // ─────────────────────────────────────────────────────────────────────────
    void TriggerAlert(string msg)
    {
        _alertText.text = msg;
        if (_alertRoutine != null) StopCoroutine(_alertRoutine);
        _alertRoutine = StartCoroutine(ShowAlert());
    }

    IEnumerator ShowAlert()
    {
        _alertBanner.SetActive(true);
        var img = _alertBanner.GetComponent<Image>();
        var rt  = _alertBanner.GetComponent<RectTransform>();
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * 6f;
            float c = Mathf.Clamp01(t);
            rt.anchoredPosition = new Vector2(0, Mathf.Lerp(-60f, 0f, c));
            img.color = new Color(C_Red.r, C_Red.g, C_Red.b, c * 0.92f);
            yield return null;
        }
        yield return new WaitForSeconds(4f);
        t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * 5f;
            float c = Mathf.Clamp01(t);
            rt.anchoredPosition = new Vector2(0, Mathf.Lerp(0f, -60f, c));
            img.color = new Color(C_Red.r, C_Red.g, C_Red.b, (1f - c) * 0.92f);
            yield return null;
        }
        _alertBanner.SetActive(false);
    }

    // ─────────────────────────────────────────────────────────────────────────
    public void OnStationClicked(int idx, SewingStationData station,
        float efficiency, float bkProb, string anomalyClass, float anomalyProb,
        WorkerBiometrics biometrics)
    {
        Transform anchor = idx < _worldAnchors.Count ? _worldAnchors[idx] : null;
        _popup.ShowForStation(idx, anchor, station, efficiency, bkProb,
            anomalyClass, anomalyProb, biometrics);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // ── UI construction ───────────────────────────────────────────────────
    void BuildCanvas()
    {
        var go = new GameObject("FactoryHUDCanvas", typeof(RectTransform));
        _canvas = go.AddComponent<Canvas>();
        _canvas.renderMode    = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder  = 50;
        var sc = go.AddComponent<CanvasScaler>();
        sc.uiScaleMode        = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        sc.referenceResolution = new Vector2(1600, 900);
        sc.matchWidthOrHeight  = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        EventSystem_Compat.EnsureExists();

        BuildTopBar();
        BuildAlertBanner();
    }

    void BuildTopBar()
    {
        var bar = NewUI("TopBar", _canvas.transform);
        var rt  = bar.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1);
        rt.pivot = new Vector2(0.5f, 1);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(0, 56);

        bar.AddComponent<Image>().color = C_Header;
        var hl = bar.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(20, 20, 8, 8);
        hl.spacing = 30;
        hl.childAlignment       = TextAnchor.MiddleLeft;
        hl.childForceExpandWidth  = false;
        hl.childForceExpandHeight = true;

        var titleT = MakeText(bar.transform, "🏭 FACTORY MONITOR", 16, FontStyle.Bold, new Color(0.85f, 0.92f, 1f));
        titleT.GetComponent<LayoutElement>().minWidth = 230;

        _scoreText = MakeText(bar.transform, "⭐ --", 20, FontStyle.Bold, C_Gold);
        _scoreText.GetComponent<LayoutElement>().minWidth = 110;

        _throughputText = MakeText(bar.transform, "📦 -- u/hr", 13, FontStyle.Normal, new Color(0.75f, 0.85f, 1f));
        _throughputText.GetComponent<LayoutElement>().flexibleWidth = 1f;

        // health ring
        var ringArea = NewUI("HealthRing", bar.transform);
        ringArea.AddComponent<LayoutElement>().minWidth = 54;

        var trackGO = NewUI("Track", ringArea.transform);
        Stretch(trackGO.GetComponent<RectTransform>(), new Vector2(2, 2), new Vector2(-2, -2));
        var trackImg          = trackGO.AddComponent<Image>();
        trackImg.type         = Image.Type.Filled;
        trackImg.fillMethod   = Image.FillMethod.Radial360;
        trackImg.fillAmount   = 1f;
        trackImg.color        = new Color(0.20f, 0.22f, 0.25f);
        trackImg.raycastTarget = false;

        var fillGO = NewUI("Fill", ringArea.transform);
        Stretch(fillGO.GetComponent<RectTransform>(), new Vector2(2, 2), new Vector2(-2, -2));
        _healthRingFill            = fillGO.AddComponent<Image>();
        _healthRingFill.type       = Image.Type.Filled;
        _healthRingFill.fillMethod = Image.FillMethod.Radial360;
        _healthRingFill.fillOrigin = (int)Image.Origin360.Top;
        _healthRingFill.fillAmount = 1f;
        _healthRingFill.color      = C_Green;
        _healthRingFill.raycastTarget = false;

        _healthText = MakeText(ringArea.transform, "-%", 10, FontStyle.Bold, Color.white);
        Stretch(_healthText.GetComponent<RectTransform>(), Vector2.zero, Vector2.zero);
        _healthText.alignment = TextAnchor.MiddleCenter;
    }

    void BuildAlertBanner()
    {
        _alertBanner = NewUI("AlertBanner", _canvas.transform);
        var rt = _alertBanner.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.15f, 0);
        rt.anchorMax = new Vector2(0.85f, 0);
        rt.pivot     = new Vector2(0.5f, 0);
        rt.anchoredPosition = new Vector2(0, 92);
        rt.sizeDelta = new Vector2(0, 46);

        _alertBanner.AddComponent<Image>().color = new Color(C_Red.r, C_Red.g, C_Red.b, 0.92f);
        _alertText = MakeText(_alertBanner.transform, "", 13, FontStyle.Bold, Color.white);
        Stretch(_alertText.GetComponent<RectTransform>(), new Vector2(12, 0), new Vector2(-12, 0));
        _alertText.alignment = TextAnchor.MiddleCenter;
        _alertBanner.SetActive(false);
    }

    // ── Mini-card strip ───────────────────────────────────────────────────
    class MiniCard
    {
        public Image  bg;
        public Image  statusOrb;
        public Image  effBar;
        public Text   effLabel;
        public Image  bkBar;
        public Text   anomalyLabel;
        public Button button;
    }

    void BuildBottomStrip(int count)
    {
        var strip = NewUI("BottomStrip", _canvas.transform);
        var rt    = strip.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0, 0); rt.anchorMax = new Vector2(1, 0);
        rt.pivot     = new Vector2(0.5f, 0);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = new Vector2(0, 92);

        strip.AddComponent<Image>().color = new Color(0.06f, 0.07f, 0.09f, 0.90f);
        var hl = strip.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(16, 16, 8, 8);
        hl.spacing = 10;
        hl.childAlignment       = TextAnchor.MiddleCenter;
        hl.childForceExpandWidth  = true;
        hl.childForceExpandHeight = true;

        for (int i = 0; i < count; i++)
            _miniCards.Add(BuildMiniCard(strip.transform, $"S{i + 1}", i));
    }

    MiniCard BuildMiniCard(Transform parent, string label, int idx)
    {
        var card = new MiniCard();

        var cardGO    = NewUI($"MiniCard_{label}", parent);
        card.bg       = cardGO.AddComponent<Image>();
        card.bg.color = C_Dark;
        card.button   = cardGO.AddComponent<Button>();
        var cols      = card.button.colors;
        cols.highlightedColor  = new Color(0.26f, 0.29f, 0.36f, 0.95f);
        cols.pressedColor      = new Color(0.16f, 0.18f, 0.22f, 0.95f);
        card.button.colors     = cols;
        card.button.targetGraphic = card.bg;

        int captured = idx;
        card.button.onClick.AddListener(() =>
        {
            if (factoryManager == null) return;
            float   eff  = _efficiencies    != null && captured < _efficiencies.Length    ? _efficiencies[captured]    : 0f;
            float   bk   = _bottleneckProbs != null && captured < _bottleneckProbs.Length ? _bottleneckProbs[captured] : 0f;
            string  acl  = _anomalyClasses  != null && captured < _anomalyClasses.Length  ? _anomalyClasses[captured]  : "Normal";
            float   ap   = _anomalyProbs    != null && captured < _anomalyProbs.Length    ? _anomalyProbs[captured]    : 0f;
            Transform anchor = captured < _worldAnchors.Count ? _worldAnchors[captured] : null;
            _popup.ShowForStation(captured, anchor,
                factoryManager.GetStation(captured), eff, bk, acl, ap,
                factoryManager.GetBiometrics(captured));
        });

        var vl = cardGO.AddComponent<VerticalLayoutGroup>();
        vl.padding = new RectOffset(6, 6, 5, 5);
        vl.spacing = 4;
        vl.childForceExpandWidth  = true;
        vl.childForceExpandHeight = false;

        // top row: orb + label + anomaly icon
        var topRow = NewUI("Top", cardGO.transform);
        topRow.AddComponent<LayoutElement>().minHeight = 18;
        var thl = topRow.AddComponent<HorizontalLayoutGroup>();
        thl.spacing = 4;
        thl.childForceExpandWidth  = false;
        thl.childForceExpandHeight = true;
        thl.childAlignment = TextAnchor.MiddleLeft;

        var orbGO = NewUI("Orb", topRow.transform);
        orbGO.AddComponent<LayoutElement>().minWidth = 12;
        card.statusOrb = orbGO.AddComponent<Image>();
        card.statusOrb.color = C_Green;
        card.statusOrb.raycastTarget = false;

        var lbl = MakeText(topRow.transform, label, 13, FontStyle.Bold, Color.white);
        lbl.GetComponent<LayoutElement>().flexibleWidth = 1f;

        card.anomalyLabel = MakeText(topRow.transform, "✔", 11, FontStyle.Bold, C_Green);
        card.anomalyLabel.GetComponent<LayoutElement>().minWidth = 16;
        card.anomalyLabel.alignment    = TextAnchor.MiddleRight;
        card.anomalyLabel.raycastTarget = false;

        // efficiency bar
        var eTrack = NewUI("EffTrack", cardGO.transform);
        eTrack.AddComponent<Image>().color = new Color(0.18f, 0.20f, 0.24f);
        eTrack.AddComponent<LayoutElement>().minHeight = 11;

        var eFill = NewUI("EffFill", eTrack.transform);
        var efRT  = eFill.GetComponent<RectTransform>();
        efRT.anchorMin = new Vector2(0, 0); efRT.anchorMax = new Vector2(0, 1);
        efRT.offsetMin = efRT.offsetMax = Vector2.zero;
        card.effBar       = eFill.AddComponent<Image>();
        card.effBar.color = C_Green;
        card.effBar.raycastTarget = false;

        card.effLabel = MakeText(cardGO.transform, "--", 10, FontStyle.Normal, new Color(0.7f, 0.8f, 0.9f));
        card.effLabel.GetComponent<LayoutElement>().minHeight = 14;
        card.effLabel.alignment = TextAnchor.MiddleCenter;

        // bottleneck thin bar
        var bTrack = NewUI("BkTrack", cardGO.transform);
        bTrack.AddComponent<Image>().color = new Color(0.15f, 0.15f, 0.18f);
        bTrack.AddComponent<LayoutElement>().minHeight = 5;

        var bFill = NewUI("BkFill", bTrack.transform);
        var bfRT  = bFill.GetComponent<RectTransform>();
        bfRT.anchorMin = new Vector2(0, 0); bfRT.anchorMax = new Vector2(0, 1);
        bfRT.offsetMin = bfRT.offsetMax = Vector2.zero;
        card.bkBar       = bFill.AddComponent<Image>();
        card.bkBar.color = C_Amber;
        card.bkBar.raycastTarget = false;

        return card;
    }

    // ── helpers ───────────────────────────────────────────────────────────
    GameObject NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    void Stretch(RectTransform rt, Vector2 oMin, Vector2 oMax)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = oMin; rt.offsetMax = oMax;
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
