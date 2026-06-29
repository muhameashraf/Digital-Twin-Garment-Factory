// VisualOverhaul.cs  ── FIXED & OPTIMISED
// Click machine  → slide-in machine data card  (left)
// Click worker   → slide-in worker biometric card (right)
// BOTTLENECK SUMMARY button (bottom-right) → slide-up factory summary
// All panels start HIDDEN. No auto-open. Single build guard.
// ─────────────────────────────────────────────────────────────────────

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class VisualOverhaul : MonoBehaviour
{
    [Header("Auto-found if empty")]
    public FactoryManager factoryManager;

    // ── Colour palette ──────────────────────────────────────────────
    static readonly Color C_BG      = new Color(0.05f,0.06f,0.10f,0.97f);
    static readonly Color C_Card    = new Color(0.09f,0.11f,0.16f,0.99f);
    static readonly Color C_Header  = new Color(0.12f,0.16f,0.24f,1.00f);
    static readonly Color C_Accent  = new Color(0.22f,0.60f,1.00f,1.00f);
    static readonly Color C_Green   = new Color(0.15f,0.90f,0.50f,1.00f);
    static readonly Color C_Amber   = new Color(1.00f,0.72f,0.10f,1.00f);
    static readonly Color C_Red     = new Color(1.00f,0.22f,0.22f,1.00f);
    static readonly Color C_Purple  = new Color(0.70f,0.30f,1.00f,1.00f);
    static readonly Color C_Text    = new Color(0.88f,0.92f,1.00f,1.00f);
    static readonly Color C_Muted   = new Color(0.55f,0.60f,0.72f,1.00f);
    static readonly Color C_TrackBG = new Color(0.15f,0.17f,0.24f,1.00f);

    // ── Runtime state ────────────────────────────────────────────────
    private Canvas     _canvas;
    private bool       _built;           // single-build guard

    private GameObject _machinePanel, _workerPanel, _bnPanel, _dimmer;
    private bool       _machineOpen, _workerOpen, _bnOpen;
    private int        _openStation = -1;
    private Coroutine  _machinePanelAnim, _workerPanelAnim, _bnPanelAnim;

    // Machine panel refs
    private Text  _mTitle, _mMachine, _mStatus, _mBottleneckShare;
    private Image _mEffFill,    _mBkFill,    _mAnomalyFill;
    private Text  _mEffVal,     _mBkVal,     _mAnomalyVal;
    private readonly Text[]  _mAttrLabel = new Text[3];
    private readonly Image[] _mAttrBar   = new Image[3];
    private readonly Text[]  _mAttrVal   = new Text[3];
    private readonly Text[]  _mSensorVal = new Text[18];

    // Worker panel refs
    private Text  _wTitle, _wStatus, _wRank;
    private Image _wHRFill,_wSpo2Fill,_wEdaFill,_wRestFill,_wActivityFill,_wHrvFill;
    private Text  _wHRVal, _wSpo2Val, _wEdaVal, _wRestVal, _wActivityVal, _wHrvVal;
    private readonly Text[] _wBioVal = new Text[20];

    // Bottleneck panel refs
    private Text  _bnMainStation, _bnRiskLevel, _bnInsight, _bnThroughput;
    private Image _bnRiskBg;
    private readonly Text[]  _bnStationName = new Text[6];
    private readonly Image[] _bnBkBar       = new Image[6];
    private readonly Text[]  _bnBkVal       = new Text[6];
    private readonly Image[] _bnEffBar      = new Image[6];
    private readonly Text[]  _bnEffVal      = new Text[6];
    private readonly Image[] _bnRankBadge   = new Image[6];
    private readonly Text[]  _bnRankLabel   = new Text[6];

    private float _pollTimer;
    private float _pulseT;
    private Image _bnBtnImg;

    // ── Lifecycle ────────────────────────────────────────────────────
    void Awake()
    {
        // SINGLETON: kill any duplicate VisualOverhaul
        var all = FindObjectsByType<VisualOverhaul>(FindObjectsSortMode.None);
        foreach (var other in all)
            if (other != this) Destroy(other.gameObject);

        // Kill orphan VO_Canvas from previous play sessions
        var scene = gameObject.scene;
        var roots = scene.GetRootGameObjects();
        foreach (var r in roots)
            if (r.name == "VO_Canvas") Destroy(r);
    }

    void Start()
    {
        if (factoryManager == null)
            factoryManager = FindAnyObjectByType<FactoryManager>();

        // Always reset - nothing auto-opens
        _machineOpen = false;
        _workerOpen  = false;
        _bnOpen      = false;
        _openStation = -1;
        _built       = false;

        // Destroy any leftover VO_Canvas from a previous play session
        foreach (var old in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            if (old.gameObject.name == "VO_Canvas") Destroy(old.gameObject);

        StartCoroutine(DeferredBuild());
    }

    IEnumerator DeferredBuild()
    {
        yield return new WaitForEndOfFrame();
        yield return new WaitForEndOfFrame();
        if (_built) yield break;
        _built = true;
        BuildCanvas();
        BuildDimmer();
        BuildMachinePanel();
        BuildWorkerPanel();
        BuildBottleneckPanel();
        BuildBottleneckButton();
    }

    void Update()
    {
        _pulseT   += Time.deltaTime;
        _pollTimer += Time.deltaTime;

        // Pulse the BN button
        if (_bnBtnImg != null)
        {
            float p = 0.85f + Mathf.Sin(_pulseT * 2.2f) * 0.15f;
            _bnBtnImg.color = new Color(0.70f * p, 0.12f * p, 0.12f * p, 0.97f);
        }

        if (_pollTimer < 0.5f) return;
        _pollTimer = 0f;
        if (_openStation >= 0 && (_machineOpen || _workerOpen)) RefreshOpenPanels();
        if (_bnOpen) RefreshBnPanel();
    }

    // ═══════════════════════════════════════════════════════════════
    // CANVAS
    // ═══════════════════════════════════════════════════════════════
    void BuildCanvas()
    {
        var go = UI("VO_Canvas", null);
        _canvas = go.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 200;
        var s = go.AddComponent<CanvasScaler>();
        s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        s.referenceResolution = new Vector2(1920,1080);
        s.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        s.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();
    }

    // ═══════════════════════════════════════════════════════════════
    // DIMMER  (transparent, only blocks clicks when panel open)
    // ═══════════════════════════════════════════════════════════════
    void BuildDimmer()
    {
        _dimmer = UI("VO_Dimmer", _canvas.transform);
        Stretch(_dimmer);
        var img = _dimmer.AddComponent<Image>();
        img.color = new Color(0,0,0,0.45f);   // lighter dim
        var btn = _dimmer.AddComponent<Button>();
        btn.transition = Selectable.Transition.None;
        btn.onClick.AddListener(CloseAll);
        _dimmer.SetActive(false);   // HIDDEN by default
    }

    // ═══════════════════════════════════════════════════════════════
    // MACHINE PANEL (slides in from LEFT, w=440)
    // ═══════════════════════════════════════════════════════════════
    void BuildMachinePanel()
    {
        _machinePanel = UI("VO_MachinePanel", _canvas.transform);
        var rt = RT(_machinePanel);
        rt.anchorMin = new Vector2(0,0.5f); rt.anchorMax = new Vector2(0,0.5f);
        rt.pivot = new Vector2(0,0.5f);
        rt.sizeDelta = new Vector2(440,820);
        rt.anchoredPosition = new Vector2(-460,0);  // parked off-screen

        _machinePanel.AddComponent<Image>().color = C_Card;

        // left accent bar
        var bar = UI("AccentBar", _machinePanel.transform);
        var brt = RT(bar); brt.anchorMin=Vector2.zero; brt.anchorMax=new Vector2(0,1);
        brt.offsetMin=Vector2.zero; brt.offsetMax=new Vector2(4,0);
        bar.AddComponent<Image>().color = C_Accent;

        // scroll
        var sv = BuildScrollView(_machinePanel.transform, out var content);

        // HEADER
        var hdr = Section(content.transform, C_Header, 68);
        var hHL = hdr.AddComponent<HorizontalLayoutGroup>();
        hHL.padding=new RectOffset(18,14,14,14); hHL.spacing=10;
        hHL.childAlignment=TextAnchor.MiddleLeft; hHL.childForceExpandHeight=false;

        var iconGO = UI("Icon",hdr.transform);
        iconGO.AddComponent<LayoutElement>().minWidth=36;
        iconGO.AddComponent<Image>().color=C_Accent;
        var iconT = Txt(iconGO.transform,"⚙",20,FontStyle.Bold,C_BG);
        Stretch(iconT.rectTransform); iconT.alignment=TextAnchor.MiddleCenter;

        var tg = UI("TG",hdr.transform);
        tg.AddComponent<LayoutElement>().flexibleWidth=1;
        var tgVL = tg.AddComponent<VerticalLayoutGroup>();
        tgVL.spacing=2; tgVL.childForceExpandWidth=true;
        _mTitle   = Txt(tg.transform,"STATION",  17,FontStyle.Bold,  C_Text);
        _mMachine = Txt(tg.transform,"Machine: -- | Tier: --",10,FontStyle.Normal,C_Muted);

        var closeGO = UI("Close",hdr.transform);
        closeGO.AddComponent<LayoutElement>().minWidth=30;
        closeGO.AddComponent<Image>().color=new Color(0.5f,0.12f,0.12f,1);
        var cb = closeGO.AddComponent<Button>(); cb.onClick.AddListener(CloseMachinePanel);
        var ct = Txt(closeGO.transform,"✕",13,FontStyle.Bold,Color.white);
        Stretch(ct.rectTransform); ct.alignment=TextAnchor.MiddleCenter;

        // STATUS ROW
        var sr = Section(content.transform,new Color(0.07f,0.09f,0.13f,1),32);
        var srHL=sr.AddComponent<HorizontalLayoutGroup>();
        srHL.padding=new RectOffset(18,14,6,6); srHL.spacing=8;
        srHL.childAlignment=TextAnchor.MiddleLeft;
        _mStatus = Txt(sr.transform,"⬤  SCANNING...",12,FontStyle.Bold,C_Green);
        _mStatus.GetComponent<LayoutElement>().flexibleWidth=1;
        _mBottleneckShare = Txt(sr.transform,"",10,FontStyle.Normal,C_Amber);

        // PREDICTION GAUGES
        AddSectionLabel(content.transform,"PREDICTION SCORES");
        var gs = Section(content.transform,C_Card,-1);
        var gsVL=gs.AddComponent<VerticalLayoutGroup>();
        gsVL.padding=new RectOffset(18,18,10,12); gsVL.spacing=10;
        gsVL.childForceExpandWidth=true; gsVL.childForceExpandHeight=false;
        gs.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
        (_mEffFill,_mEffVal)         = GaugeRow(gs.transform,"⚡  Efficiency",     C_Accent);
        (_mBkFill, _mBkVal)          = GaugeRow(gs.transform,"🔥  Bottleneck Risk",C_Red);
        (_mAnomalyFill,_mAnomalyVal) = GaugeRow(gs.transform,"🧬  Anomaly",        C_Purple);

        // ATTRIBUTION
        AddSectionLabel(content.transform,"TOP FACTORS");
        var at = Section(content.transform,C_Card,-1);
        var atVL=at.AddComponent<VerticalLayoutGroup>();
        atVL.padding=new RectOffset(18,18,10,12); atVL.spacing=8;
        atVL.childForceExpandWidth=true;
        at.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
        for(int r=0;r<3;r++)
        {
            var row=UI($"AR{r}",at.transform);
            row.AddComponent<VerticalLayoutGroup>().spacing=3;
            ((VerticalLayoutGroup)row.GetComponent<VerticalLayoutGroup>()).childForceExpandWidth=true;
            row.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
            _mAttrLabel[r]=Txt(row.transform,"",10,FontStyle.Normal,C_Text);
            _mAttrLabel[r].GetComponent<LayoutElement>().minHeight=14;
            var bg2=UI("BG",row.transform); bg2.AddComponent<Image>().color=C_TrackBG;
            bg2.AddComponent<LayoutElement>().minHeight=12;
            var fill=UI("F",bg2.transform);
            var fRT=RT(fill); fRT.anchorMin=new Vector2(0,0); fRT.anchorMax=new Vector2(0,1);
            fRT.offsetMin=fRT.offsetMax=Vector2.zero;
            _mAttrBar[r]=fill.AddComponent<Image>(); _mAttrBar[r].color=C_Amber;
            var vgo=UI("V",bg2.transform); Stretch(vgo);
            _mAttrVal[r]=Txt(vgo.transform,"",9,FontStyle.Bold,Color.white);
            _mAttrVal[r].alignment=TextAnchor.MiddleRight;
        }

        // LIVE SENSORS
        AddSectionLabel(content.transform,"LIVE SENSORS");
        var ss=Section(content.transform,C_Card,-1);
        var sg=UI("Grid",ss.transform); Stretch(sg);
        var grid=sg.AddComponent<GridLayoutGroup>();
        grid.cellSize=new Vector2(196,24); grid.spacing=new Vector2(4,2);
        grid.constraint=GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount=2; grid.padding=new RectOffset(8,8,8,8);
        ss.AddComponent<LayoutElement>().minHeight=Mathf.CeilToInt(18/2f)*26f+16f;
        ss.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
        var sensorDefs=SewingStationData.SensorDefinitions;
        for(int s=0;s<sensorDefs.Length&&s<18;s++)
        {
            var cell=UI($"S{s}",sg.transform);
            var cHL=cell.AddComponent<HorizontalLayoutGroup>();
            cHL.spacing=4; cHL.childForceExpandWidth=false;
            cHL.childAlignment=TextAnchor.MiddleLeft;
            var nt=Txt(cell.transform,sensorDefs[s].name,9,FontStyle.Normal,C_Muted);
            nt.GetComponent<LayoutElement>().minWidth=108;
            _mSensorVal[s]=Txt(cell.transform,"--",9,FontStyle.Bold,C_Text);
        }

        _machinePanel.SetActive(false);   // HIDDEN
    }

    // ═══════════════════════════════════════════════════════════════
    // WORKER PANEL (slides in from RIGHT, w=400)
    // ═══════════════════════════════════════════════════════════════
    void BuildWorkerPanel()
    {
        _workerPanel=UI("VO_WorkerPanel",_canvas.transform);
        var rt=RT(_workerPanel);
        rt.anchorMin=new Vector2(1,0.5f); rt.anchorMax=new Vector2(1,0.5f);
        rt.pivot=new Vector2(1,0.5f);
        rt.sizeDelta=new Vector2(400,700);
        rt.anchoredPosition=new Vector2(420,0);  // parked off-screen

        _workerPanel.AddComponent<Image>().color=C_Card;

        var bar=UI("AccentBar",_workerPanel.transform);
        var brt=RT(bar); brt.anchorMin=new Vector2(1,0); brt.anchorMax=Vector2.one;
        brt.offsetMin=new Vector2(-4,0); brt.offsetMax=Vector2.zero;
        bar.AddComponent<Image>().color=C_Green;

        BuildScrollView(_workerPanel.transform, out var content);

        // HEADER
        var hdr=Section(content.transform,C_Header,68);
        var hHL=hdr.AddComponent<HorizontalLayoutGroup>();
        hHL.padding=new RectOffset(14,14,14,14); hHL.spacing=10;
        hHL.childAlignment=TextAnchor.MiddleLeft; hHL.childForceExpandHeight=false;

        var iconGO=UI("Icon",hdr.transform);
        iconGO.AddComponent<LayoutElement>().minWidth=36;
        iconGO.AddComponent<Image>().color=C_Green;
        var iT=Txt(iconGO.transform,"W",18,FontStyle.Bold,C_BG);
        Stretch(iT.rectTransform); iT.alignment=TextAnchor.MiddleCenter;

        var tg=UI("TG",hdr.transform);
        tg.AddComponent<LayoutElement>().flexibleWidth=1;
        var tgVL=tg.AddComponent<VerticalLayoutGroup>();
        tgVL.spacing=2; tgVL.childForceExpandWidth=true;
        _wTitle =Txt(tg.transform,"WORKER",17,FontStyle.Bold,C_Text);
        _wStatus=Txt(tg.transform,"",  11,FontStyle.Bold,C_Green);
        _wRank  =Txt(tg.transform,"",  10,FontStyle.Italic,C_Amber);

        var closeGO=UI("Close",hdr.transform);
        closeGO.AddComponent<LayoutElement>().minWidth=30;
        closeGO.AddComponent<Image>().color=new Color(0.5f,0.12f,0.12f,1);
        var cb=closeGO.AddComponent<Button>(); cb.onClick.AddListener(CloseWorkerPanel);
        var ct=Txt(closeGO.transform,"✕",13,FontStyle.Bold,Color.white);
        Stretch(ct.rectTransform); ct.alignment=TextAnchor.MiddleCenter;

        // VITALS
        AddSectionLabel(content.transform,"VITAL SIGNS");
        var vs=Section(content.transform,C_Card,-1);
        var vsVL=vs.AddComponent<VerticalLayoutGroup>();
        vsVL.padding=new RectOffset(14,14,10,12); vsVL.spacing=10;
        vsVL.childForceExpandWidth=true;
        vs.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
        (_wHRFill,       _wHRVal)       = GaugeRow(vs.transform,"Heart Rate (bpm)", C_Red);
        (_wHrvFill,      _wHrvVal)      = GaugeRow(vs.transform,"HRV RMSSD (ms)",   C_Purple);
        (_wSpo2Fill,     _wSpo2Val)     = GaugeRow(vs.transform,"SpO2 (%)",          C_Accent);
        (_wEdaFill,      _wEdaVal)      = GaugeRow(vs.transform,"EDA (uS)",          C_Amber);
        (_wRestFill,     _wRestVal)     = GaugeRow(vs.transform,"Hours Since Rest",  C_Red);
        (_wActivityFill, _wActivityVal) = GaugeRow(vs.transform,"Activity Level",    C_Green);

        // ALL BIOMETRICS
        AddSectionLabel(content.transform,"ALL BIOMETRICS");
        var bioS=Section(content.transform,C_Card,-1);
        var bioG=UI("BG",bioS.transform); Stretch(bioG);
        var bg2=bioG.AddComponent<GridLayoutGroup>();
        bg2.cellSize=new Vector2(178,24); bg2.spacing=new Vector2(4,2);
        bg2.constraint=GridLayoutGroup.Constraint.FixedColumnCount;
        bg2.constraintCount=2; bg2.padding=new RectOffset(8,8,8,8);
        bioS.AddComponent<LayoutElement>().minHeight=Mathf.CeilToInt(20/2f)*26f+16f;
        bioS.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
        var bioDefs=WorkerBiometrics.FieldDefinitions;
        for(int b=0;b<bioDefs.Length&&b<20;b++)
        {
            var cell=UI($"B{b}",bioG.transform);
            var cHL=cell.AddComponent<HorizontalLayoutGroup>();
            cHL.spacing=4; cHL.childForceExpandWidth=false;
            cHL.childAlignment=TextAnchor.MiddleLeft;
            var nt=Txt(cell.transform,bioDefs[b].name,9,FontStyle.Normal,C_Muted);
            nt.GetComponent<LayoutElement>().minWidth=100;
            _wBioVal[b]=Txt(cell.transform,"--",9,FontStyle.Bold,C_Text);
        }

        _workerPanel.SetActive(false);   // HIDDEN
    }

    // ═══════════════════════════════════════════════════════════════
    // BOTTLENECK BUTTON (bottom-right, always visible, no auto-open)
    // ═══════════════════════════════════════════════════════════════
    void BuildBottleneckButton()
    {
        var btnGO=UI("VO_BnButton",_canvas.transform);
        var brt=RT(btnGO);
        brt.anchorMin=new Vector2(1,0); brt.anchorMax=new Vector2(1,0);
        brt.pivot=new Vector2(1,0);
        brt.sizeDelta=new Vector2(200,50);
        brt.anchoredPosition=new Vector2(-16,16);

        _bnBtnImg=btnGO.AddComponent<Image>();
        _bnBtnImg.color=new Color(0.70f,0.12f,0.12f,0.95f);
        var btn=btnGO.AddComponent<Button>();
        var cols=btn.colors;
        cols.highlightedColor=new Color(0.90f,0.22f,0.22f,1f);
        cols.pressedColor=new Color(0.45f,0.07f,0.07f,1f);
        btn.colors=cols; btn.targetGraphic=_bnBtnImg;
        btn.onClick.AddListener(OpenBnPanel);

        var inner=UI("Inner",btnGO.transform); Stretch(inner);
        var iHL=inner.AddComponent<HorizontalLayoutGroup>();
        iHL.padding=new RectOffset(12,12,8,8); iHL.spacing=8;
        iHL.childAlignment=TextAnchor.MiddleCenter;

        var tg=UI("Texts",inner.transform);
        tg.AddComponent<LayoutElement>().flexibleWidth=1;
        var tgVL=tg.AddComponent<VerticalLayoutGroup>(); tgVL.spacing=1;
        Txt(tg.transform,"BOTTLENECK",9,FontStyle.Bold,new Color(1,0.72f,0.72f,1));
        Txt(tg.transform,"SUMMARY",  13,FontStyle.Bold,Color.white);
    }

    // ═══════════════════════════════════════════════════════════════
    // BOTTLENECK PANEL (slides up from BOTTOM)
    // ═══════════════════════════════════════════════════════════════
    void BuildBottleneckPanel()
    {
        _bnPanel=UI("VO_BnPanel",_canvas.transform);
        var rt=RT(_bnPanel);
        rt.anchorMin=new Vector2(0.08f,0); rt.anchorMax=new Vector2(0.92f,0);
        rt.pivot=new Vector2(0.5f,0);
        rt.sizeDelta=new Vector2(0,620);
        rt.anchoredPosition=new Vector2(0,-640);  // parked off-screen

        _bnPanel.AddComponent<Image>().color=C_BG;

        // top glow line
        var gl=UI("GL",_bnPanel.transform);
        var glRT=RT(gl); glRT.anchorMin=new Vector2(0,1); glRT.anchorMax=new Vector2(1,1);
        glRT.offsetMin=new Vector2(0,-3); glRT.offsetMax=Vector2.zero;
        gl.AddComponent<Image>().color=C_Red;

        BuildScrollView(_bnPanel.transform, out var content);

        // HEADER
        var hdr=Section(content.transform,C_Header,60);
        var hHL=hdr.AddComponent<HorizontalLayoutGroup>();
        hHL.padding=new RectOffset(22,18,12,12); hHL.spacing=12;
        hHL.childAlignment=TextAnchor.MiddleLeft; hHL.childForceExpandHeight=false;

        var tg=UI("TG",hdr.transform); tg.AddComponent<LayoutElement>().flexibleWidth=1;
        var tgVL=tg.AddComponent<VerticalLayoutGroup>(); tgVL.spacing=2;
        Txt(tg.transform,"BOTTLENECK ANALYSIS",16,FontStyle.Bold,C_Red);
        _bnThroughput=Txt(tg.transform,"Line throughput: --",10,FontStyle.Normal,C_Muted);

        var riskGO=UI("Risk",hdr.transform);
        _bnRiskBg=riskGO.AddComponent<Image>(); _bnRiskBg.color=C_Red;
        riskGO.AddComponent<LayoutElement>().minWidth=110;
        var rVL=riskGO.AddComponent<VerticalLayoutGroup>(); rVL.padding=new RectOffset(8,8,6,6);
        _bnRiskLevel=Txt(riskGO.transform,"CRITICAL",14,FontStyle.Bold,Color.white);
        _bnRiskLevel.alignment=TextAnchor.MiddleCenter;

        var closeGO=UI("Close",hdr.transform);
        closeGO.AddComponent<LayoutElement>().minWidth=30;
        closeGO.AddComponent<Image>().color=new Color(0.4f,0.12f,0.12f,1);
        var cb=closeGO.AddComponent<Button>(); cb.onClick.AddListener(CloseBnPanel);
        var ct=Txt(closeGO.transform,"✕",13,FontStyle.Bold,Color.white);
        Stretch(ct.rectTransform); ct.alignment=TextAnchor.MiddleCenter;

        // PRIMARY BOTTLENECK ROW
        var pr=Section(content.transform,new Color(0.16f,0.05f,0.05f,1),48);
        var prHL=pr.AddComponent<HorizontalLayoutGroup>();
        prHL.padding=new RectOffset(22,22,10,10); prHL.spacing=12;
        prHL.childAlignment=TextAnchor.MiddleLeft;
        Txt(pr.transform,"PRIMARY BOTTLENECK:",11,FontStyle.Bold,new Color(1f,0.6f,0.6f,1));
        _bnMainStation=Txt(pr.transform,"--",16,FontStyle.Bold,Color.white);
        _bnMainStation.GetComponent<LayoutElement>().flexibleWidth=1;

        // AI INSIGHT
        var ins=Section(content.transform,new Color(0.06f,0.10f,0.07f,1),-1);
        var insVL=ins.AddComponent<VerticalLayoutGroup>();
        insVL.padding=new RectOffset(22,22,10,12); insVL.spacing=4;
        insVL.childForceExpandWidth=true;
        ins.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
        Txt(ins.transform,"AI INSIGHT",10,FontStyle.Bold,C_Green);
        _bnInsight=Txt(ins.transform,"Waiting for data...",11,FontStyle.Italic,new Color(0.75f,0.92f,0.80f,1));
        _bnInsight.horizontalOverflow=HorizontalWrapMode.Wrap;
        _bnInsight.GetComponent<LayoutElement>().minHeight=28;

        // PER-STATION ROWS
        AddSectionLabel(content.transform,"ALL STATIONS");
        for(int i=0;i<6;i++)
        {
            var row=Section(content.transform, i%2==0 ? C_Card : new Color(0.07f,0.09f,0.13f,1), 52);
            var rHL=row.AddComponent<HorizontalLayoutGroup>();
            rHL.padding=new RectOffset(18,18,8,8); rHL.spacing=10;
            rHL.childAlignment=TextAnchor.MiddleLeft;

            var ng=UI("NG",row.transform); ng.AddComponent<LayoutElement>().minWidth=90;
            var ngVL=ng.AddComponent<VerticalLayoutGroup>(); ngVL.spacing=3;
            _bnStationName[i]=Txt(ng.transform,$"Station {i+1}",11,FontStyle.Bold,C_Text);

            _bnRankBadge[i]=UI($"Rk{i}",ng.transform).AddComponent<Image>();
            _bnRankBadge[i].color=C_Accent;
            _bnRankBadge[i].GetComponent<RectTransform>().sizeDelta=new Vector2(76,16);
            _bnRankLabel[i]=Txt(_bnRankBadge[i].transform,"RANK",8,FontStyle.Bold,Color.white);
            _bnRankLabel[i].alignment=TextAnchor.MiddleCenter;
            Stretch(_bnRankLabel[i].rectTransform);

            // Efficiency
            var eg=UI("EG",row.transform); eg.AddComponent<LayoutElement>().flexibleWidth=1;
            var egVL=eg.AddComponent<VerticalLayoutGroup>(); egVL.spacing=3;
            Txt(eg.transform,"EFFICIENCY",8,FontStyle.Normal,C_Muted);
            var et=UI("ET",eg.transform); et.AddComponent<Image>().color=C_TrackBG;
            et.AddComponent<LayoutElement>().minHeight=12;
            var ef=UI("EF",et.transform);
            var efRT=RT(ef); efRT.anchorMin=new Vector2(0,0); efRT.anchorMax=new Vector2(0,1);
            efRT.offsetMin=efRT.offsetMax=Vector2.zero;
            _bnEffBar[i]=ef.AddComponent<Image>(); _bnEffBar[i].color=C_Accent;
            _bnEffVal[i]=Txt(eg.transform,"--",10,FontStyle.Bold,C_Text);

            // BN Risk
            var bg2=UI("BG",row.transform); bg2.AddComponent<LayoutElement>().flexibleWidth=1;
            var bgVL=bg2.AddComponent<VerticalLayoutGroup>(); bgVL.spacing=3;
            Txt(bg2.transform,"BN RISK",8,FontStyle.Normal,C_Muted);
            var bt=UI("BT",bg2.transform); bt.AddComponent<Image>().color=C_TrackBG;
            bt.AddComponent<LayoutElement>().minHeight=12;
            var bf=UI("BF",bt.transform);
            var bfRT=RT(bf); bfRT.anchorMin=new Vector2(0,0); bfRT.anchorMax=new Vector2(0,1);
            bfRT.offsetMin=bfRT.offsetMax=Vector2.zero;
            _bnBkBar[i]=bf.AddComponent<Image>(); _bnBkBar[i].color=C_Red;
            _bnBkVal[i]=Txt(bg2.transform,"--",10,FontStyle.Bold,C_Text);
        }

        _bnPanel.SetActive(false);   // HIDDEN
    }

    // ═══════════════════════════════════════════════════════════════
    // PUBLIC API (called by Station3DVisual on click)
    // ═══════════════════════════════════════════════════════════════
    public void OpenMachinePanel(int idx)
    {
        _openStation=idx;
        RefreshOpenPanels();
        _dimmer.SetActive(true);
        _machinePanel.SetActive(true);
        if (_machinePanelAnim != null) StopCoroutine(_machinePanelAnim);
        _machinePanelAnim=StartCoroutine(SlideIn(RT(_machinePanel),new Vector2(-460,0),Vector2.zero));
        _machineOpen=true;
    }

    public void OpenWorkerPanel(int idx)
    {
        _openStation=idx;
        RefreshOpenPanels();
        _dimmer.SetActive(true);
        _workerPanel.SetActive(true);
        if (_workerPanelAnim != null) StopCoroutine(_workerPanelAnim);
        _workerPanelAnim=StartCoroutine(SlideIn(RT(_workerPanel),new Vector2(420,0),Vector2.zero));
        _workerOpen=true;
    }

    void CloseMachinePanel()
    {
        _machineOpen=false;
        if (_machinePanelAnim != null) StopCoroutine(_machinePanelAnim);
        _machinePanelAnim=StartCoroutine(SlideOut(RT(_machinePanel),new Vector2(-460,0),()=>{
            _machinePanel.SetActive(false);
            if(!_workerOpen&&!_bnOpen){_dimmer.SetActive(false);_openStation=-1;}
        }));
    }

    void CloseWorkerPanel()
    {
        _workerOpen=false;
        if (_workerPanelAnim != null) StopCoroutine(_workerPanelAnim);
        _workerPanelAnim=StartCoroutine(SlideOut(RT(_workerPanel),new Vector2(420,0),()=>{
            _workerPanel.SetActive(false);
            if(!_machineOpen&&!_bnOpen){_dimmer.SetActive(false);_openStation=-1;}
        }));
    }

    void OpenBnPanel()
    {
        RefreshBnPanel();
        _dimmer.SetActive(true);
        _bnPanel.SetActive(true);
        if (_bnPanelAnim != null) StopCoroutine(_bnPanelAnim);
        _bnPanelAnim=StartCoroutine(SlideIn(RT(_bnPanel),new Vector2(0,-640),Vector2.zero));
        _bnOpen=true;
    }

    void CloseBnPanel()
    {
        _bnOpen=false;
        if (_bnPanelAnim != null) StopCoroutine(_bnPanelAnim);
        _bnPanelAnim=StartCoroutine(SlideOut(RT(_bnPanel),new Vector2(0,-640),()=>{
            _bnPanel.SetActive(false);
            if(!_machineOpen&&!_workerOpen)_dimmer.SetActive(false);
        }));
    }

    void CloseAll()
    {
        if (_machineOpen) CloseMachinePanel();
        if (_workerOpen)  CloseWorkerPanel();
        if (_bnOpen)      CloseBnPanel();
    }

    // ═══════════════════════════════════════════════════════════════
    // DATA REFRESH
    // ═══════════════════════════════════════════════════════════════
    void RefreshOpenPanels()
    {
        if (factoryManager==null||_openStation<0) return;
        int i=_openStation;
        var station=factoryManager.GetStation(i);
        var bio=factoryManager.GetBiometrics(i);
        if (station==null) return;

        var eff=factoryManager.LastPredictedEfficiencies;
        var bk =factoryManager.LastBottleneckProbs;
        var an =factoryManager.LastAnomalyClasses;
        var anP=factoryManager.LastAnomalyProbs;

        float effVal =(eff!=null&&i<eff.Length)?eff[i]:0f;
        float bkVal  =(bk !=null&&i<bk.Length) ?bk[i] :0f;
        string anCls =(an !=null&&i<an.Length)  ?an[i] :"Normal";
        float anProb =(anP!=null&&i<anP.Length) ?anP[i]:0f;

        bool isBn=bkVal>0.5f; bool isW=bkVal>0.25f;

        if (_machineOpen&&_mTitle!=null)
        {
            _mTitle.text=station.stationName.ToUpper();
            _mMachine.text=$"Machine: {station.machineType}  |  Tier: {station.experienceTier}";

            if (isBn)      {_mStatus.text="⬤  BOTTLENECK";_mStatus.color=C_Red;}
            else if(isW)   {_mStatus.text="⬤  AT RISK";   _mStatus.color=C_Amber;}
            else           {_mStatus.text="⬤  NOMINAL";   _mStatus.color=C_Green;}

            float pSum=0f; if(bk!=null)foreach(var p in bk)pSum+=p;
            float share=(pSum>0.001f&&bk!=null)?bkVal/pSum*100f:0f;
            _mBottleneckShare.text=$"BN Share: {share:F1}%";

            SetGauge(_mEffFill,   _mEffVal,   effVal/130f, $"{effVal:F1}%",            effVal>=80f?C_Green:effVal>=60f?C_Amber:C_Red);
            SetGauge(_mBkFill,    _mBkVal,    bkVal,       $"{bkVal:P0}",              isBn?C_Red:isW?C_Amber:C_Green);
            bool isAbn=anCls!="Normal";
            SetGauge(_mAnomalyFill,_mAnomalyVal,anProb,    isAbn?$"{anCls} ({anProb:P0})":"Normal", isAbn?C_Purple:C_Green);

            var defs=SewingStationData.SensorDefinitions;
            for(int s=0;s<defs.Length&&s<_mSensorVal.Length;s++)
            {
                if(_mSensorVal[s]!=null&&station.Sensors.TryGetValue(defs[s].name,out var ch))
                {
                    float v=ch.value;
                    float t01=Mathf.InverseLerp(defs[s].min,defs[s].max,v);
                    _mSensorVal[s].text=$"{v:F2}";
                    _mSensorVal[s].color=t01>0.8f?C_Red:t01>0.6f?C_Amber:C_Text;
                }
            }
            for(int r=0;r<3;r++)
            {
                if(_mAttrLabel[r]!=null)_mAttrLabel[r].text="";
                if(_mAttrBar[r]!=null)_mAttrBar[r].rectTransform.anchorMax=new Vector2(0,1);
                if(_mAttrVal[r]!=null)_mAttrVal[r].text="";
            }
        }

        if (_workerOpen&&_wTitle!=null&&bio!=null)
        {
            _wTitle.text=$"WORKER — {station.stationName}";
            string ws; Color wc;
            if     (anCls.Contains("Cardiac")||anCls.Contains("Down")){ws="CARDIAC RISK";wc=C_Red;}
            else if(anCls.Contains("Exhaust"))                          {ws="EXHAUSTED";  wc=C_Amber;}
            else if(anCls.Contains("Panic"))                            {ws="PANIC";      wc=C_Purple;}
            else if(anCls.Contains("Inactive"))                         {ws="INACTIVE";   wc=C_Muted;}
            else if(anCls!="Normal")                                    {ws=anCls;         wc=C_Amber;}
            else                                                          {ws="NOMINAL";    wc=C_Green;}
            _wStatus.text=ws; _wStatus.color=wc;

            string rank;
            if     (effVal>=100f)rank="ELITE PERFORMER";
            else if(effVal>=85f) rank="PRO";
            else if(effVal>=70f) rank="SKILLED";
            else if(effVal>=55f) rank="DEVELOPING";
            else                 rank="NEEDS SUPPORT";
            _wRank.text=rank;

            if(bio.Values.TryGetValue("heart_rate_bpm",      out float hr))  SetGauge(_wHRFill,      _wHRVal,      Mathf.InverseLerp(55,180,hr),  $"{hr:F0} bpm",  hr>130?C_Red:hr>100?C_Amber:C_Green);
            if(bio.Values.TryGetValue("hrv_rmssd_ms",        out float hrv)) SetGauge(_wHrvFill,     _wHrvVal,     Mathf.InverseLerp(5,80,hrv),   $"{hrv:F1} ms",  hrv<20?C_Red:hrv<40?C_Amber:C_Green);
            if(bio.Values.TryGetValue("spo2_pct",            out float spo)) SetGauge(_wSpo2Fill,    _wSpo2Val,    Mathf.InverseLerp(85,100,spo), $"{spo:F1}%",    spo<93?C_Red:C_Green);
            if(bio.Values.TryGetValue("eda_microsiemens",    out float eda)) SetGauge(_wEdaFill,     _wEdaVal,     Mathf.InverseLerp(0.2f,5,eda), $"{eda:F2} uS",  eda>3.5f?C_Red:eda>2f?C_Amber:C_Green);
            if(bio.Values.TryGetValue("hours_since_rest",    out float hrs)) SetGauge(_wRestFill,    _wRestVal,    Mathf.InverseLerp(0,16,hrs),   $"{hrs:F1} h",   hrs>10?C_Red:hrs>7?C_Amber:C_Green);
            if(bio.Values.TryGetValue("activity_level_0_10", out float act)) SetGauge(_wActivityFill,_wActivityVal,Mathf.InverseLerp(0,10,act),   $"{act:F1}/10",  act<2?C_Muted:act<5?C_Amber:C_Green);

            var bioDefs=WorkerBiometrics.FieldDefinitions;
            for(int b=0;b<bioDefs.Length&&b<_wBioVal.Length;b++)
                if(_wBioVal[b]!=null&&bio.Values.TryGetValue(bioDefs[b].name,out float bv))
                    _wBioVal[b].text=$"{bv:F2}";
        }
    }

    void RefreshBnPanel()
    {
        if (factoryManager==null) return;
        var eff=factoryManager.LastPredictedEfficiencies;
        var bk =factoryManager.LastBottleneckProbs;
        if (eff==null||bk==null) return;

        int bnIdx=factoryManager.CurrentBottleneckIndex;
        float pSum=0f; foreach(var p in bk)pSum+=p;
        float avgBk=bk.Length>0?pSum/bk.Length:0f;
        string rl; Color rc;
        if     (avgBk<0.25f){rl="LOW";     rc=C_Green;}
        else if(avgBk<0.45f){rl="MEDIUM";  rc=C_Amber;}
        else if(avgBk<0.65f){rl="HIGH";    rc=C_Red;}
        else                {rl="CRITICAL";rc=C_Red;}

        if(_bnRiskBg   !=null)_bnRiskBg.color   =rc;
        if(_bnRiskLevel!=null)_bnRiskLevel.text  =rl;
        if(_bnMainStation!=null)_bnMainStation.text=bnIdx>=0?$"Station {bnIdx+1} ({bk[bnIdx]:P0})":"--";

        float tp=factoryManager.LineThroughputUnitsPerHr;
        if(_bnThroughput!=null)_bnThroughput.text=$"Line throughput: {tp:F0} units/hr";

        for(int i=0;i<6&&i<eff.Length&&i<bk.Length;i++)
        {
            bool bn=(i==bnIdx&&bk[i]>0.5f); bool w=bk[i]>0.25f;
            Color ec=eff[i]>=80f?C_Green:eff[i]>=60f?C_Amber:C_Red;
            Color bc=bn?C_Red:w?C_Amber:C_Green;
            if(_bnEffBar[i]!=null){_bnEffBar[i].rectTransform.anchorMax=new Vector2(Mathf.Clamp01(eff[i]/130f),1);_bnEffBar[i].color=ec;}
            if(_bnEffVal[i]!=null){_bnEffVal[i].text=$"{eff[i]:F1}%";_bnEffVal[i].color=ec;}
            if(_bnBkBar[i] !=null){_bnBkBar[i].rectTransform.anchorMax=new Vector2(Mathf.Clamp01(bk[i]),1);_bnBkBar[i].color=bc;}
            if(_bnBkVal[i] !=null){_bnBkVal[i].text=$"{bk[i]:P0}";_bnBkVal[i].color=bc;}

            string rkl; Color rkc;
            if     (eff[i]>=100f){rkl="ELITE";    rkc=new Color(1f,0.85f,0.1f,1);}
            else if(eff[i]>=85f) {rkl="PRO";      rkc=new Color(0.72f,0.72f,0.76f,1);}
            else if(eff[i]>=70f) {rkl="SKILLED";  rkc=new Color(0.7f,0.45f,0.15f,1);}
            else if(eff[i]>=55f) {rkl="DEVELOPING";rkc=C_Accent;}
            else                 {rkl="STRUGGLING";rkc=C_Red;}
            if(bn){rkl="BOTTLENECK";rkc=C_Red;}
            if(_bnRankBadge[i]!=null)_bnRankBadge[i].color=rkc;
            if(_bnRankLabel[i]!=null)_bnRankLabel[i].text=rkl;
        }

        if(_bnInsight!=null&&bnIdx>=0&&bnIdx<eff.Length)
            _bnInsight.text=$"Station {bnIdx+1} is the primary bottleneck with {bk[bnIdx]:P0} risk and {eff[bnIdx]:F1}% efficiency. Consider redistributing tasks to recover line throughput.";
    }

    // ═══════════════════════════════════════════════════════════════
    // ANIMATION
    // ═══════════════════════════════════════════════════════════════
    IEnumerator SlideIn(RectTransform rt, Vector2 from, Vector2 to)
    {
        rt.anchoredPosition=from;
        float t=0;
        while(t<1f)
        {
            t+=Time.deltaTime*5f;
            float e=1f-Mathf.Pow(1f-Mathf.Clamp01(t),3);
            rt.anchoredPosition=Vector2.Lerp(from,to,e);
            yield return null;
        }
        rt.anchoredPosition=to;
    }

    IEnumerator SlideOut(RectTransform rt, Vector2 to, System.Action onDone)
    {
        Vector2 from=rt.anchoredPosition;
        float t=0;
        while(t<1f)
        {
            t+=Time.deltaTime*7f;
            float e=Mathf.Clamp01(t)*Mathf.Clamp01(t);
            rt.anchoredPosition=Vector2.Lerp(from,to,e);
            yield return null;
        }
        rt.anchoredPosition=to;
        onDone?.Invoke();
    }

    // ═══════════════════════════════════════════════════════════════
    // HELPERS
    // ═══════════════════════════════════════════════════════════════
    ScrollRect BuildScrollView(Transform parent, out Transform content)
    {
        var sv=UI("SV",parent); Stretch(sv);
        var sr=sv.AddComponent<ScrollRect>(); sr.horizontal=false;
        var vp=UI("VP",sv.transform); Stretch(vp);
        vp.AddComponent<Image>().color=new Color(0,0,0,0.01f);
        vp.AddComponent<Mask>().showMaskGraphic=false;
        sr.viewport=RT(vp);
        var c=UI("Content",vp.transform);
        var cRT=RT(c); cRT.anchorMin=new Vector2(0,1); cRT.anchorMax=new Vector2(1,1);
        cRT.pivot=new Vector2(0.5f,1);
        var vl=c.AddComponent<VerticalLayoutGroup>();
        vl.spacing=0; vl.childForceExpandWidth=true; vl.childForceExpandHeight=false;
        vl.padding=new RectOffset(0,0,0,16);
        c.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
        sr.content=cRT;
        content=c.transform;
        return sr;
    }

    GameObject UI(string name, Transform parent)
    {
        var go=new GameObject(name,typeof(RectTransform));
        if(parent!=null) go.transform.SetParent(parent,false);
        return go;
    }

    void Stretch(GameObject go){Stretch(RT(go));}
    void Stretch(RectTransform rt)
    {
        rt.anchorMin=Vector2.zero; rt.anchorMax=Vector2.one;
        rt.offsetMin=rt.offsetMax=Vector2.zero;
    }

    RectTransform RT(GameObject go)=>go.GetComponent<RectTransform>();

    Text Txt(Transform parent, string text, int size, FontStyle style, Color color)
    {
        var go=UI("T",parent);
        go.AddComponent<LayoutElement>();
        var t=go.AddComponent<Text>();
        t.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize=size; t.fontStyle=style; t.color=color; t.text=text;
        t.horizontalOverflow=HorizontalWrapMode.Overflow;
        t.verticalOverflow=VerticalWrapMode.Overflow;
        return t;
    }

    GameObject Section(Transform parent, Color bg, float minH)
    {
        var go=UI("Sec",parent);
        go.AddComponent<Image>().color=bg;
        if(minH>0) go.AddComponent<LayoutElement>().minHeight=minH;
        return go;
    }

    void AddSectionLabel(Transform parent, string text)
    {
        var go=UI("SL",parent);
        go.AddComponent<Image>().color=new Color(0.10f,0.13f,0.20f,1);
        go.AddComponent<LayoutElement>().minHeight=26;
        var hl=go.AddComponent<HorizontalLayoutGroup>();
        hl.padding=new RectOffset(18,14,5,5);
        var t=Txt(go.transform,text,9,FontStyle.Bold,C_Accent);
        t.horizontalOverflow=HorizontalWrapMode.Wrap;
    }

    (Image fill, Text val) GaugeRow(Transform parent, string label, Color fillColor)
    {
        var row=UI("GR",parent);
        var rvl=row.AddComponent<VerticalLayoutGroup>();
        rvl.spacing=4; rvl.childForceExpandWidth=true;
        row.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;

        var top=UI("Top",row.transform); top.AddComponent<LayoutElement>().minHeight=16;
        var tHL=top.AddComponent<HorizontalLayoutGroup>(); tHL.childForceExpandWidth=false;
        var lb=Txt(top.transform,label,10,FontStyle.Normal,C_Muted);
        lb.GetComponent<LayoutElement>().flexibleWidth=1;
        var vt=Txt(top.transform,"--",11,FontStyle.Bold,fillColor);
        vt.GetComponent<LayoutElement>().minWidth=80;
        vt.alignment=TextAnchor.MiddleRight;

        var track=UI("Tr",row.transform); track.AddComponent<Image>().color=C_TrackBG;
        track.AddComponent<LayoutElement>().minHeight=10;
        var fill=UI("Fl",track.transform);
        var fRT=RT(fill); fRT.anchorMin=new Vector2(0,0); fRT.anchorMax=new Vector2(0,1);
        fRT.offsetMin=fRT.offsetMax=Vector2.zero;
        var fi=fill.AddComponent<Image>(); fi.color=fillColor;

        return (fi,vt);
    }

    void SetGauge(Image fill, Text label, float t01, string txt, Color color)
    {
        t01=Mathf.Clamp01(t01);
        fill.rectTransform.anchorMax=new Vector2(t01,fill.rectTransform.anchorMax.y);
        fill.color=color; label.text=txt; label.color=color;
    }
}
