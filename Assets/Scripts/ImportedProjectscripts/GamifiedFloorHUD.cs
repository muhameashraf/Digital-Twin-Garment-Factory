// GamifiedFloorHUD.cs
// ─────────────────────────────────────────────────────────────────────────────
// Lives ENTIRELY on Display 1 (the 3D factory floor), on its own Canvas
// pinned to that display -- separate from the dashboard Canvas, which now
// lives permanently on Display 2 (see DualDisplayManager.cs). This is the
// gamified layer requested on top of the floor view:
//   - a bottom strip of mini station cards (click = open gamified popup)
//   - a bounce-in popup per station with rank badges + bar-style stats,
//     built ONLY from fields FactoryManager/SewingStationData/WorkerBiometrics
//     actually expose -- no invented sensor names.
//
// This does NOT replace StationPopupController (the detailed sensor/
// biometric dashboard popup) -- that keeps doing its job on Display 2 when
// opened from the dashboard's "View details" button or a 3D click. This is
// a second, lighter-weight, gamified read-out specifically for Display 1,
// since glancing at a packed data table while looking at the 3D floor on a
// different monitor is awkward.
//
// SETUP:
//   1. Attach to the same GameObject as FactoryManager (or GameManager).
//   2. Assign "factoryManager" or leave empty to auto-find.
//   3. Press Play. A bottom strip of station cards appears ON DISPLAY 1.
//      Clicking a card opens the gamified popup for that station, bounces
//      in, and stays live (refreshed every second).
// ─────────────────────────────────────────────────────────────────────────────

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class GamifiedFloorHUD : MonoBehaviour
{
    [Header("References (auto-found if empty)")]
    public FactoryManager factoryManager;
    public int displayIndex = 0; // Display 1

    // ── canvas / layout ───────────────────────────────────────────────────
    private Canvas _canvas;
    private GameObject _bottomStrip;
    private readonly List<MiniCard> _miniCards = new List<MiniCard>();

    // ── popup ──────────────────────────────────────────────────────────────
    private RectTransform _popupCard;
    private Image _popupGlow;
    private Text _popupTitle, _popupMachineBadge, _popupTierBadge, _popupRank, _popupStatus, _popupInsight;
    private Image _effBar, _bkBar, _restBar, _activityBar;
    private Text _effVal, _bkVal, _restVal, _activityVal;
    private int _openStation = -1;
    private Coroutine _popupAnim;

    private float _pollTimer;

    // ── colours ────────────────────────────────────────────────────────────
    static readonly Color C_Green  = new Color(0.22f, 0.85f, 0.45f);
    static readonly Color C_Amber  = new Color(0.95f, 0.75f, 0.20f);
    static readonly Color C_Red    = new Color(0.90f, 0.25f, 0.22f);
    static readonly Color C_Blue   = new Color(0.25f, 0.60f, 0.95f);
    static readonly Color C_Panel  = new Color(0.10f, 0.11f, 0.14f, 0.97f);
    static readonly Color C_Dark   = new Color(0.06f, 0.07f, 0.09f, 0.88f);
    static readonly Color C_Header = new Color(0.14f, 0.16f, 0.20f, 1f);

void Start()
    {
        if (factoryManager == null)
            factoryManager = FindAnyObjectByType<FactoryManager>();

        // IMPORTANT: defer canvas creation by one frame. FactoryManager's own
        // Start() calls BuildDashboard(), which does
        // FindAnyObjectByType<Canvas>() and REUSES whatever canvas it finds
        // first as the dashboard host if one already exists in the scene.
        // Unity does not guarantee Start() ordering across different
        // GameObjects, so if THIS canvas were created in the same frame as
        // FactoryManager's, there's a real race: FactoryManager could find
        // and hijack GamifiedFloorCanvas as its dashboard, building the
        // entire station-panel dashboard inside what's supposed to be the
        // Display-1-only gamified overlay (this actually happened in
        // testing). Waiting one frame guarantees FactoryManager.Start()
        // (and therefore BuildDashboard()) has already run and
        // claimed/created its own canvas before this one is created, so
        // there is nothing left for it to mistakenly grab.
        StartCoroutine(DeferredInit());
    }

    IEnumerator DeferredInit()
    {
        yield return null;

        BuildCanvas();
        BuildBottomStrip();
        BuildPopupCard();

        StartCoroutine(EntryPulse());
    }

    void Update()
    {
        _pollTimer += Time.deltaTime;
        if (_pollTimer >= 1f)
        {
            _pollTimer = 0f;
            RefreshAll();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    void BuildCanvas()
    {
        var go = new GameObject("GamifiedFloorCanvas", typeof(RectTransform));
        _canvas = go.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.targetDisplay = displayIndex; // pinned to Display 1, independent of the dashboard canvas
        _canvas.sortingOrder = 50;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 900);
        go.AddComponent<GraphicRaycaster>();
        EventSystem_Compat.EnsureExists();
    }

    // ── bottom strip of mini cards (one per station) ──────────────────────
    class MiniCard
    {
        public Image bg, statusOrb, effBar;
        public Text label, effLabel;
        public Button button;
    }

    void BuildBottomStrip()
    {
        int count = factoryManager != null ? factoryManager.stationCount : 6;

        _bottomStrip = NewUI("BottomStrip", _canvas.transform);
        var rt = _bottomStrip.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0, 0);
        rt.anchorMax = new Vector2(1, 0);
        rt.pivot     = new Vector2(0.5f, 0);
        rt.sizeDelta = new Vector2(0, 78);

        _bottomStrip.AddComponent<Image>().color = C_Dark;
        var hl = _bottomStrip.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(16, 16, 8, 8);
        hl.spacing = 10;
        hl.childAlignment = TextAnchor.MiddleCenter;
        hl.childForceExpandWidth = true;
        hl.childForceExpandHeight = true;

        for (int i = 0; i < count; i++)
        {
            int captured = i;
            var card = BuildMiniCard(_bottomStrip.transform, $"S{i + 1}");
            card.button.onClick.AddListener(() => OpenPopup(captured));
            _miniCards.Add(card);
        }
    }

    MiniCard BuildMiniCard(Transform parent, string label)
    {
        var card = new MiniCard();
        var cardGO = NewUI($"MiniCard_{label}", parent);
        card.bg = cardGO.AddComponent<Image>();
        card.bg.color = C_Panel;
        card.button = cardGO.AddComponent<Button>();
        var colors = card.button.colors;
        colors.highlightedColor = new Color(0.28f, 0.32f, 0.40f, 1f);
        colors.pressedColor     = new Color(0.16f, 0.18f, 0.22f, 1f);
        card.button.colors = colors;
        card.button.targetGraphic = card.bg;

        var vl = cardGO.AddComponent<VerticalLayoutGroup>();
        vl.padding = new RectOffset(6, 6, 5, 5);
        vl.spacing = 4;
        vl.childForceExpandWidth = true;
        vl.childForceExpandHeight = false;

        var topRow = NewUI("Top", cardGO.transform);
        topRow.AddComponent<LayoutElement>().minHeight = 16;
        var topHL = topRow.AddComponent<HorizontalLayoutGroup>();
        topHL.spacing = 4;
        topHL.childForceExpandWidth = false;
        topHL.childAlignment = TextAnchor.MiddleLeft;

        var orbGO = NewUI("Orb", topRow.transform);
        orbGO.AddComponent<LayoutElement>().minWidth = 10;
        card.statusOrb = orbGO.AddComponent<Image>();
        card.statusOrb.color = C_Green;
        card.statusOrb.raycastTarget = false;

        card.label = MakeText(topRow.transform, label, 12, FontStyle.Bold, Color.white);
        card.label.GetComponent<LayoutElement>().flexibleWidth = 1f;

        var effTrack = NewUI("EffTrack", cardGO.transform);
        effTrack.AddComponent<Image>().color = new Color(0.18f, 0.20f, 0.24f);
        effTrack.AddComponent<LayoutElement>().minHeight = 10;
        var effFillGO = NewUI("EffFill", effTrack.transform);
        var efRT = effFillGO.GetComponent<RectTransform>();
        efRT.anchorMin = new Vector2(0, 0); efRT.anchorMax = new Vector2(0, 1);
        efRT.offsetMin = efRT.offsetMax = Vector2.zero;
        card.effBar = effFillGO.AddComponent<Image>();
        card.effBar.color = C_Green;
        card.effBar.raycastTarget = false;

        card.effLabel = MakeText(cardGO.transform, "--", 10, FontStyle.Normal, new Color(0.7f, 0.8f, 0.9f));
        card.effLabel.GetComponent<LayoutElement>().minHeight = 14;
        card.effLabel.alignment = TextAnchor.MiddleCenter;

        return card;
    }

    // ── popup card ─────────────────────────────────────────────────────────
    void BuildPopupCard()
    {
        var cardGO = NewUI("GamifiedPopup", _canvas.transform);
        _popupCard = cardGO.GetComponent<RectTransform>();
        _popupCard.anchorMin = _popupCard.anchorMax = new Vector2(0.5f, 0.55f);
        _popupCard.pivot = new Vector2(0.5f, 0.5f);
        _popupCard.sizeDelta = new Vector2(280, 320);

        var glowGO = NewUI("Glow", cardGO.transform);
        var glowRT = glowGO.GetComponent<RectTransform>();
        glowRT.anchorMin = Vector2.zero; glowRT.anchorMax = Vector2.one;
        glowRT.offsetMin = new Vector2(-6, -6); glowRT.offsetMax = new Vector2(6, 6);
        _popupGlow = glowGO.AddComponent<Image>();
        _popupGlow.color = new Color(C_Blue.r, C_Blue.g, C_Blue.b, 0.20f);
        _popupGlow.raycastTarget = false;

        var bg = cardGO.AddComponent<Image>();
        bg.color = C_Panel;
        cardGO.AddComponent<Button>().transition = Selectable.Transition.None;

        var vl = cardGO.AddComponent<VerticalLayoutGroup>();
        vl.childForceExpandWidth = true;
        vl.childForceExpandHeight = false;
        cardGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var headerGO = NewUI("Header", cardGO.transform);
        headerGO.AddComponent<Image>().color = C_Header;
        var hl = headerGO.AddComponent<HorizontalLayoutGroup>();
        hl.padding = new RectOffset(10, 10, 8, 8);
        hl.spacing = 6;
        hl.childAlignment = TextAnchor.MiddleLeft;
        headerGO.AddComponent<LayoutElement>().minHeight = 40;

        _popupTitle = MakeText(headerGO.transform, "", 14, FontStyle.Bold, Color.white);
        _popupTitle.GetComponent<LayoutElement>().flexibleWidth = 1f;

        var closeBtnGO = NewUI("Close", headerGO.transform);
        closeBtnGO.AddComponent<LayoutElement>().minWidth = 24;
        var closeImg = closeBtnGO.AddComponent<Image>();
        closeImg.color = new Color(0.4f, 0.18f, 0.18f, 1f);
        var closeBtn = closeBtnGO.AddComponent<Button>();
        closeBtn.onClick.AddListener(ClosePopup);
        var closeLabel = MakeText(closeBtnGO.transform, "X", 12, FontStyle.Bold, Color.white);
        var clRT = closeLabel.GetComponent<RectTransform>();
        clRT.anchorMin = Vector2.zero; clRT.anchorMax = Vector2.one; clRT.offsetMin = clRT.offsetMax = Vector2.zero;
        closeLabel.alignment = TextAnchor.MiddleCenter;

        _popupStatus = MakeText(headerGO.transform, "", 10, FontStyle.Bold, C_Green);
        _popupStatus.alignment = TextAnchor.MiddleRight;

        var badgeRow = NewUI("BadgeRow", cardGO.transform);
        badgeRow.AddComponent<Image>().color = new Color(0.13f, 0.15f, 0.18f, 1f);
        var br = badgeRow.AddComponent<HorizontalLayoutGroup>();
        br.padding = new RectOffset(10, 10, 5, 5);
        br.spacing = 8;
        br.childAlignment = TextAnchor.MiddleLeft;
        badgeRow.AddComponent<LayoutElement>().minHeight = 30;

        _popupMachineBadge = MakeBadge(badgeRow.transform, "⚙ --", new Color(0.22f, 0.40f, 0.65f));
        _popupTierBadge    = MakeBadge(badgeRow.transform, "★ --", new Color(0.55f, 0.35f, 0.10f));
        _popupRank = MakeText(badgeRow.transform, "...", 11, FontStyle.Bold, C_Amber);
        _popupRank.GetComponent<LayoutElement>().flexibleWidth = 1f;
        _popupRank.alignment = TextAnchor.MiddleRight;

        var bodyGO = NewUI("Body", cardGO.transform);
        var bodyVL = bodyGO.AddComponent<VerticalLayoutGroup>();
        bodyVL.padding = new RectOffset(10, 10, 8, 8);
        bodyVL.spacing = 8;
        bodyVL.childForceExpandWidth = true;
        bodyGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        (_effBar, _effVal)            = MakeStatRow(bodyGO.transform, "⚡ Efficiency");
        (_bkBar, _bkVal)              = MakeStatRow(bodyGO.transform, "🔥 Bottleneck Risk");
        (_restBar, _restVal)          = MakeStatRow(bodyGO.transform, "💤 Hours Since Rest");
        (_activityBar, _activityVal)  = MakeStatRow(bodyGO.transform, "🏃 Activity Level");

        var footerGO = NewUI("Footer", cardGO.transform);
        footerGO.AddComponent<Image>().color = new Color(0.08f, 0.09f, 0.12f, 1f);
        var fl = footerGO.AddComponent<VerticalLayoutGroup>();
        fl.padding = new RectOffset(10, 10, 7, 7);
        footerGO.AddComponent<LayoutElement>().minHeight = 40;
        _popupInsight = MakeText(footerGO.transform, "", 10, FontStyle.Italic, new Color(0.75f, 0.85f, 1f));
        _popupInsight.horizontalOverflow = HorizontalWrapMode.Wrap;

        cardGO.SetActive(false);
    }

    (Image bar, Text val) MakeStatRow(Transform parent, string label)
    {
        var rowGO = NewUI($"Stat_{label}", parent);
        var vl = rowGO.AddComponent<VerticalLayoutGroup>();
        vl.spacing = 2;
        vl.childForceExpandWidth = true;
        rowGO.AddComponent<LayoutElement>().minHeight = 34;

        var labelRow = NewUI("LabelRow", rowGO.transform);
        var hl = labelRow.AddComponent<HorizontalLayoutGroup>();
        labelRow.AddComponent<LayoutElement>().minHeight = 16;
        var lbl = MakeText(labelRow.transform, label, 10, FontStyle.Normal, new Color(0.65f, 0.65f, 0.70f));
        lbl.GetComponent<LayoutElement>().flexibleWidth = 1f;
        var val = MakeText(labelRow.transform, "--", 10, FontStyle.Bold, Color.white);
        val.GetComponent<LayoutElement>().minWidth = 70;
        val.alignment = TextAnchor.MiddleRight;

        var trackGO = NewUI("Track", rowGO.transform);
        trackGO.AddComponent<Image>().color = new Color(0.22f, 0.22f, 0.25f);
        trackGO.AddComponent<LayoutElement>().minHeight = 10;
        var fillGO = NewUI("Fill", trackGO.transform);
        var fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0, 0); fillRT.anchorMax = new Vector2(0, 1);
        fillRT.offsetMin = fillRT.offsetMax = Vector2.zero;
        var fillImg = fillGO.AddComponent<Image>();
        fillImg.color = C_Green;
        fillImg.raycastTarget = false;

        return (fillImg, val);
    }

    Text MakeBadge(Transform parent, string txt, Color bg)
    {
        var go = NewUI("Badge", parent);
        go.AddComponent<Image>().color = bg;
        go.AddComponent<LayoutElement>().minWidth = 60;
        var t = MakeText(go.transform, txt, 10, FontStyle.Bold, Color.white);
        var rt = t.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(5, 2); rt.offsetMax = new Vector2(-5, -2);
        t.alignment = TextAnchor.MiddleCenter;
        return t;
    }

    // ── data refresh ──────────────────────────────────────────────────────
    void RefreshAll()
    {
        if (factoryManager == null) return;

        var eff = factoryManager.LastPredictedEfficiencies;
        var bk  = factoryManager.LastBottleneckProbs;
        if (eff == null || eff.Length == 0) return;

        for (int i = 0; i < _miniCards.Count && i < eff.Length; i++)
        {
            float e = eff[i];
            float b = (bk != null && i < bk.Length) ? bk[i] : 0f;
            bool isBad = b > 0.5f, isWarn = b > 0.25f;

            _miniCards[i].effBar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(e / 130f), 1f);
            _miniCards[i].effBar.color = e >= 80f ? C_Green : e >= 60f ? C_Amber : C_Red;
            _miniCards[i].effLabel.text = $"{e:F0}%";
            _miniCards[i].statusOrb.color = isBad ? C_Red : isWarn ? C_Amber : C_Green;
        }

        if (_openStation >= 0) RefreshPopupContent(_openStation);
    }

    void OpenPopup(int stationIndex)
    {
        if (_openStation == stationIndex && _popupCard.gameObject.activeSelf)
        {
            ClosePopup();
            return;
        }
        _openStation = stationIndex;
        RefreshPopupContent(stationIndex);
        _popupCard.gameObject.SetActive(true);
        if (_popupAnim != null) StopCoroutine(_popupAnim);
        _popupAnim = StartCoroutine(BounceIn());

        // also surface the full detailed popup on Display 2 for cross-reference
        factoryManager?.OpenStationPopup(stationIndex);
    }

    void ClosePopup()
    {
        _openStation = -1;
        if (_popupAnim != null) StopCoroutine(_popupAnim);
        _popupAnim = StartCoroutine(BounceOut());
    }

    void RefreshPopupContent(int i)
    {
        if (factoryManager == null) return;
        var station = factoryManager.GetStation(i);
        var bio = factoryManager.GetBiometrics(i);
        if (station == null) return;

        var effArr = factoryManager.LastPredictedEfficiencies;
        var bkArr  = factoryManager.LastBottleneckProbs;
        float eff = (effArr != null && i < effArr.Length) ? effArr[i] : 0f;
        float bkP = (bkArr  != null && i < bkArr.Length)  ? bkArr[i]  : 0f;
        bool isBad = bkP > 0.5f, isWarn = bkP > 0.25f;

        _popupTitle.text = station.stationName.ToUpper();
        _popupMachineBadge.text = $"⚙ {station.machineType}";
        _popupTierBadge.text    = $"★ {station.experienceTier}";

        if (isBad)       { _popupStatus.text = "⚠ BOTTLENECK"; _popupStatus.color = C_Red; }
        else if (isWarn) { _popupStatus.text = "⚡ AT RISK";    _popupStatus.color = C_Amber; }
        else             { _popupStatus.text = "✔ NOMINAL";    _popupStatus.color = C_Green; }

        SetBar(_effBar, _effVal, eff / 130f, $"{eff:F0}%", C_Blue);
        SetBar(_bkBar, _bkVal, bkP, $"{bkP:P0}", isBad ? C_Red : isWarn ? C_Amber : C_Green);

        float rest = 0f, activity = 0f;
        float restRaw = 0f, activityRaw = 0f;
        bool hasBio = bio != null;
        if (hasBio)
        {
            if (bio.Values.TryGetValue("hours_since_rest", out float h)) { restRaw = h; rest = Mathf.InverseLerp(0f, 16f, h); }
            if (bio.Values.TryGetValue("activity_level_0_10", out float a)) { activityRaw = a; activity = Mathf.InverseLerp(0f, 10f, a); }
        }
        SetBar(_restBar, _restVal, rest, hasBio ? $"{restRaw:F1}h" : "--",
               rest > 0.7f ? C_Red : rest > 0.4f ? C_Amber : C_Green);
        SetBar(_activityBar, _activityVal, activity, hasBio ? $"{activityRaw:F1}/10" : "--", C_Blue);

        string rank;
        if      (eff >= 100f) rank = "🥇 ELITE";
        else if (eff >= 85f)  rank = "🥈 PRO";
        else if (eff >= 70f)  rank = "🥉 SKILLED";
        else if (eff >= 55f)  rank = "🔵 DEVELOPING";
        else                  rank = "🔴 STRUGGLING";
        _popupRank.text = rank;

        _popupGlow.color = isBad   ? new Color(C_Red.r, C_Red.g, C_Red.b, 0.25f)
                          : isWarn ? new Color(C_Amber.r, C_Amber.g, C_Amber.b, 0.20f)
                                   : new Color(C_Blue.r, C_Blue.g, C_Blue.b, 0.18f);

        _popupInsight.text = isBad  ? "⟶ Line bottleneck -- check upstream WIP and capacity."
                            : isWarn ? "⟶ At risk -- monitor closely this cycle."
                                     : "⟶ Running optimally. Keep it up!";
    }

    void SetBar(Image fill, Text label, float t01, string txt, Color col)
    {
        t01 = Mathf.Clamp01(t01);
        fill.rectTransform.anchorMax = new Vector2(t01, fill.rectTransform.anchorMax.y);
        fill.color = col;
        label.text = txt;
        label.color = col;
    }

    // ── animations ────────────────────────────────────────────────────────
    IEnumerator EntryPulse()
    {
        while (true)
        {
            float t = 0f;
            while (t < 1f)
            {
                t += Time.deltaTime * 1.2f;
                float a = 0.85f + Mathf.Sin(t * Mathf.PI) * 0.08f;
                var c = C_Dark; c.a = a * C_Dark.a;
                _bottomStrip.GetComponent<Image>().color = c;
                yield return null;
            }
            yield return new WaitForSeconds(3f);
        }
    }

    IEnumerator BounceIn()
    {
        _popupCard.localScale = new Vector3(0.3f, 0.3f, 1f);
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * 7f;
            float s = BounceEase(Mathf.Clamp01(t));
            _popupCard.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
        _popupCard.localScale = Vector3.one;
    }

    IEnumerator BounceOut()
    {
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * 9f;
            float s = Mathf.Lerp(1f, 0f, Mathf.Clamp01(t) * Mathf.Clamp01(t));
            _popupCard.localScale = new Vector3(s, s, 1f);
            yield return null;
        }
        _popupCard.gameObject.SetActive(false);
    }

    float BounceEase(float t)
    {
        if (t < 0.7f) return Mathf.Lerp(0.3f, 1.12f, t / 0.7f);
        return Mathf.Lerp(1.12f, 1f, (t - 0.7f) / 0.3f);
    }

    // ── low-level helpers ─────────────────────────────────────────────────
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
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.fontStyle = style;
        t.color = col;
        t.text = content;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }
}
