using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class DashboardAdapter : MonoBehaviour
{
    [Header("Panel Roots")]
    [SerializeField] private Transform   globalSummaryRoot;
    [SerializeField] private Transform[] stationPanelRoots;

    private struct GaugeRefs   { public Image fill; public Text label; }
    private struct AttrBarRefs { public Text featureLabel; public Image fill; public Text valLabel; }
    private struct DepRowRefs  { public Text from; public Text arrow; public Image fill; public Text pct; }
    private struct StationRefs
    {
        public Text header;
        public GaugeRefs bottleneckGauge, efficiencyGauge, anomalyGauge;
        public Text bottleneckShareText;
        public AttrBarRefs[] attrBars;
    }
    private struct GlobalRefs
    {
        public Text efficiencyText, bnBadgeText, riskBadgeText, avgBpText, insightText;
        public GaugeRefs efficiencyGauge;
        public Image riskBadgeBg;
        public DepRowRefs[] depRows;
    }
    private struct SensorRowRefs
    {
        public string sensorName;
        public Slider slider;
        public Text valueText;
        public Toggle toggle;
    }
    private struct PopupRefs
    {
        public GameObject root;
        public Text header;
        public GaugeRefs effGauge, bpGauge, anomGauge;
        public Text[] attrTexts, sensorTexts, bioTexts;
    }

    private GlobalRefs        _global;
    private StationRefs[]     _stations;
    private SensorRowRefs[][] _sensorRows;
    private PopupRefs         _popup;
    private int               _popupStationIndex = -1;
    private SimulationManager.CycleResult _lastResult;
    private bool _hasResult;

    private static readonly Color GoodGreen  = new Color(0.25f, 0.75f, 0.35f);
    private static readonly Color BadRed     = new Color(0.85f, 0.25f, 0.20f);
    private static readonly Color LowRisk    = new Color(0.20f, 0.70f, 0.30f);
    private static readonly Color MediumRisk = new Color(0.85f, 0.65f, 0.10f);
    private static readonly Color HighRisk   = new Color(0.85f, 0.25f, 0.20f);

    private void Awake()
    {
        CacheGlobalRefs(); CacheStationRefs(); CacheSensorRowRefs(); CachePopupRefs();
    }
    private void Start()
    {
        WireSensorInteractivity(); WireDetailsButtons(); WirePopupCloseButtons(); HidePopup();
    }
    private void OnEnable()  => SimulationManager.OnCycleComplete += HandleCycle;
    private void OnDisable() => SimulationManager.OnCycleComplete -= HandleCycle;

    private void Update()
    {
        if (SimulationManager.Instance == null) return;
        for (int i = 0; i < _sensorRows.Length; i++)
        {
            var st = SimulationManager.Instance.GetStation(i);
            if (st == null) continue;
            for (int s = 0; s < _sensorRows[i].Length; s++)
            {
                var row = _sensorRows[i][s];
                if (!st.Sensors.TryGetValue(row.sensorName, out var ch)) continue;
                if (ch.autoSimulate && row.slider != null) row.slider.SetValueWithoutNotify(ch.value);
                if (row.valueText != null) row.valueText.text = ch.value.ToString("F2");
                if (row.toggle != null) row.toggle.SetIsOnWithoutNotify(!ch.autoSimulate);
            }
        }
        if (_popupStationIndex >= 0) RefreshPopupSensorTexts(_popupStationIndex);
    }

    private void HandleCycle(SimulationManager.CycleResult r)
    {
        _lastResult = r; _hasResult = true;
        UpdateGlobal(r);
        for (int i = 0; i < _stations.Length; i++) UpdateStation(i, r);
        if (_popupStationIndex >= 0) RefreshPopupMetrics(_popupStationIndex);
    }

    private void UpdateGlobal(SimulationManager.CycleResult r)
    {
        var effs = r.PredictedEfficiencies; var bps = r.BottleneckProbs;
        if (effs == null || bps == null) return;
        float avgEff = 0f, avgBp = 0f;
        for (int i = 0; i < effs.Length; i++) { avgEff += effs[i]; avgBp += bps[i]; }
        avgEff /= effs.Length; avgBp /= effs.Length;
        SetText(_global.efficiencyText, $"Avg Efficiency: {avgEff:F1}%");
        SetGauge(_global.efficiencyGauge, avgEff / 100f, BadRed, GoodGreen, $"{avgEff:F1}%");
        SetText(_global.bnBadgeText, $"Station {r.PrimaryBottleneckIndex + 1}");
        float risk = bps[r.PrimaryBottleneckIndex];
        Color rc; string rl;
        if      (risk < 0.3f) { rc = LowRisk;    rl = "Low Risk";    }
        else if (risk < 0.6f) { rc = MediumRisk; rl = "Medium Risk"; }
        else                  { rc = HighRisk;   rl = "High Risk";   }
        if (_global.riskBadgeBg != null) _global.riskBadgeBg.color = rc;
        SetText(_global.riskBadgeText, rl);
        SetText(_global.avgBpText, $"Avg Bottleneck Risk: {avgBp * 100f:F1}%");
        if (r.DependencyFeatures != null)
        {
            for (int d = 0; d < _global.depRows.Length && d < r.DependencyFeatures.Count; d++)
            {
                var dep = r.DependencyFeatures[d]; var row = _global.depRows[d];
                float pct = Mathf.Clamp01(dep.wip_accum_rate / 100f);
                SetText(row.from, $"St {dep.seq}"); SetText(row.arrow, "->");
                SetFill(row.fill, pct, GoodGreen, BadRed);
                SetText(row.pct, $"{dep.wip_accum_rate:F0} u/hr");
            }
        }
        SetText(_global.insightText, r.AIInsight ?? "");
    }

    private void UpdateStation(int i, SimulationManager.CycleResult r)
    {
        if (i >= _stations.Length) return;
        var refs = _stations[i];
        float eff = r.PredictedEfficiencies != null && i < r.PredictedEfficiencies.Length ? r.PredictedEfficiencies[i] : 0f;
        float bp  = r.BottleneckProbs        != null && i < r.BottleneckProbs.Length       ? r.BottleneckProbs[i]        : 0f;
        var st = SimulationManager.Instance?.GetStation(i);
        if (st != null) SetText(refs.header, $"{st.stationName}   Machine: {st.machineType}   Tier: {st.experienceTier}");
        SetGauge(refs.bottleneckGauge, bp,         GoodGreen, BadRed,   $"{bp * 100f:F0}%");
        SetGauge(refs.efficiencyGauge, eff / 100f, BadRed,   GoodGreen, $"{eff:F1}%");
        string anomCls = r.AnomalyClasses != null && i < r.AnomalyClasses.Length ? r.AnomalyClasses[i] : "Normal";
        float  anomPrb = r.AnomalyProbs   != null && i < r.AnomalyProbs.Length   ? r.AnomalyProbs[i]   : 0f;
        bool   anom    = anomCls != "Normal" && anomCls != "Healthy";
        SetGauge(refs.anomalyGauge, anom ? anomPrb : 0f, GoodGreen, BadRed,
                 anom ? $"{anomCls} ({anomPrb:P0})" : "Normal");
        SetText(refs.bottleneckShareText, $"Bottleneck share: {bp * 100f:F1}%");
        bool isPrimary = i == r.PrimaryBottleneckIndex && r.PrimaryAttribution != null;
        for (int a = 0; a < refs.attrBars.Length; a++)
        {
            var bar = refs.attrBars[a];
            if (isPrimary && a < r.PrimaryAttribution.Count)
            {
                var attr = r.PrimaryAttribution[a];
                SetText(bar.featureLabel, $"{attr.featureName}  [{attr.direction}]");
                SetFill(bar.fill, Mathf.Clamp01(attr.probabilityDrop), GoodGreen, BadRed);
                SetText(bar.valLabel, $"-{attr.probabilityDrop:P0}");
            }
            else { SetText(bar.featureLabel, ""); SetText(bar.valLabel, ""); ClearFill(bar.fill); }
        }
    }

    private void OpenPopup(int idx)
    {
        _popupStationIndex = idx;
        if (_popup.root != null) _popup.root.SetActive(true);
        var st = SimulationManager.Instance?.GetStation(idx);
        if (st != null && _popup.header != null)
            _popup.header.text = $"{st.stationName}  |  {st.machineType}  |  {st.experienceTier}";
        RefreshPopupMetrics(idx);
        RefreshPopupSensorTexts(idx);
    }

    private void HidePopup() { _popupStationIndex = -1; if (_popup.root != null) _popup.root.SetActive(false); }

    private void RefreshPopupMetrics(int i)
    {
        if (!_hasResult) return;
        float eff = _lastResult.PredictedEfficiencies != null && i < _lastResult.PredictedEfficiencies.Length ? _lastResult.PredictedEfficiencies[i] : 0f;
        float bp  = _lastResult.BottleneckProbs        != null && i < _lastResult.BottleneckProbs.Length       ? _lastResult.BottleneckProbs[i]        : 0f;
        SetGauge(_popup.effGauge,  eff / 100f, BadRed,   GoodGreen, $"{eff:F1}%");
        SetGauge(_popup.bpGauge,   bp,         GoodGreen, BadRed,   $"{bp * 100f:F0}%");
        string anomCls = _lastResult.AnomalyClasses != null && i < _lastResult.AnomalyClasses.Length ? _lastResult.AnomalyClasses[i] : "Normal";
        float  anomPrb = _lastResult.AnomalyProbs   != null && i < _lastResult.AnomalyProbs.Length   ? _lastResult.AnomalyProbs[i]   : 0f;
        bool   anom    = anomCls != "Normal" && anomCls != "Healthy";
        SetGauge(_popup.anomGauge, anom ? anomPrb : 0f, GoodGreen, BadRed,
                 anom ? $"{anomCls} ({anomPrb:P0})" : "Normal");
        if (_popup.attrTexts != null && SimulationManager.Instance?.modelRunner != null && _lastResult.DependencyFeatures != null)
        {
            var attrs = BottleneckAttribution.GetTopContributors(
                SimulationManager.Instance.modelRunner, _lastResult.DependencyFeatures, i, bp, 3);
            for (int a = 0; a < _popup.attrTexts.Length; a++)
            {
                if (_popup.attrTexts[a] == null) continue;
                _popup.attrTexts[a].text = (attrs != null && a < attrs.Count)
                    ? $"{attrs[a].featureName}: -{attrs[a].probabilityDrop:P0} [{attrs[a].direction}]" : "";
            }
        }
    }

  private void RefreshPopupSensorTexts(int i)
{
    var station = SimulationManager.Instance?.GetStation(i);
    if (station == null) return; 
    
    var bio = SimulationManager.Instance?.GetBiometrics(i); 
    
    if (_popup.sensorTexts != null)
    {
        int s = 0;
        foreach (var def in SewingStationData.SensorDefinitions)
        {
            if (s >= _popup.sensorTexts.Length || _popup.sensorTexts[s] == null) break;
            float v = station.Sensors.TryGetValue(def.name, out var ch) ? ch.value : 0f;
            _popup.sensorTexts[s].text = $"{def.name}: {v:F3}"; s++;
        }
    }
    if (_popup.bioTexts != null && bio != null)
    {
        var fields = WorkerBiometrics.FieldDefinitions;
        for (int b = 0; b < _popup.bioTexts.Length && b < fields.Length; b++)
        {
            if (_popup.bioTexts[b] == null) continue;
            
            // FIX: Use fields[b].name to index into the bio values if it's a dictionary
            float val = 0f;
            if (bio.Values != null)
            {
                // If bio.Values is a Dictionary<string, float>
                bio.Values.TryGetValue(fields[b].name, out val);
            }

            _popup.bioTexts[b].text = $"{fields[b].name}: {val:F3}";
        }
    }
}
    private void WireDetailsButtons()
    {
        if (stationPanelRoots == null) return;
        for (int i = 0; i < stationPanelRoots.Length; i++)
        {
            var panel = stationPanelRoots[i];
            if (panel == null || panel.childCount <= 10) continue;
            var btn = panel.GetChild(10).GetComponent<Button>();
            if (btn == null) continue;
            int c = i; btn.onClick.AddListener(() => OpenPopup(c));
        }
    }

    private void WirePopupCloseButtons()
    {
        if (_popup.root == null) return;
        var backdropBtn = _popup.root.GetComponent<Button>();
        if (backdropBtn != null) backdropBtn.onClick.AddListener(HidePopup);
        var card = _popup.root.transform.GetChild(0);
        if (card != null && card.childCount > 0)
        {
            var headerRow = card.GetChild(0);
            if (headerRow != null && headerRow.childCount > 1)
            {
                var closeBtn = headerRow.GetChild(1).GetComponent<Button>();
                if (closeBtn != null) closeBtn.onClick.AddListener(HidePopup);
            }
        }
    }

    private void WireSensorInteractivity()
    {
        if (SimulationManager.Instance == null) return;
        for (int i = 0; i < _sensorRows.Length; i++)
        {
            var station = SimulationManager.Instance.GetStation(i);
            if (station == null) continue;
            for (int s = 0; s < _sensorRows[i].Length; s++)
            {
                var row = _sensorRows[i][s];
                if (!station.Sensors.TryGetValue(row.sensorName, out var ch)) continue;
                var def = System.Array.Find(SewingStationData.SensorDefinitions, d => d.name == row.sensorName);
                if (row.slider != null) { row.slider.minValue = def.min; row.slider.maxValue = def.max; row.slider.value = ch.value; }
                if (row.toggle != null)
                {
                    var chan = ch; var sldr = row.slider;
                    row.toggle.SetIsOnWithoutNotify(!chan.autoSimulate);
                    row.toggle.onValueChanged.AddListener(m => { chan.autoSimulate = !m; if (!m && sldr != null) sldr.SetValueWithoutNotify(chan.value); });
                }
                if (row.slider != null) { var chan = ch; row.slider.onValueChanged.AddListener(v => { if (!chan.autoSimulate) chan.value = v; }); }
            }
        }
    }

    private void CacheGlobalRefs()
    {
        if (globalSummaryRoot == null) return;
        var c = globalSummaryRoot;
        _global = new GlobalRefs
        {
            efficiencyText  = ChildText(c, 1),
            efficiencyGauge = CacheGauge(c.GetChild(2)),
            bnBadgeText     = ChildText(c.GetChild(3).GetChild(0), 0),
            riskBadgeBg     = c.GetChild(3).GetChild(1).GetComponent<Image>(),
            riskBadgeText   = ChildText(c.GetChild(3).GetChild(1), 0),
            avgBpText       = ChildText(c, 4),
            insightText     = ChildText(c, 11),
            depRows         = new DepRowRefs[5]
        };
        BumpFontSizes(c, 15);
        for (int d = 0; d < 5; d++)
        {
            var row = c.GetChild(6 + d);
            _global.depRows[d] = new DepRowRefs
            {
                from  = row.GetChild(0).GetComponent<Text>(),
                arrow = row.GetChild(1).GetComponent<Text>(),
                fill  = row.GetChild(2).childCount > 0 ? row.GetChild(2).GetChild(0).GetComponent<Image>() : null,
                pct   = row.GetChild(3).GetComponent<Text>()
            };
        }
    }

    private void CacheStationRefs()
    {
        if (stationPanelRoots == null) return;
        _stations = new StationRefs[stationPanelRoots.Length];
        for (int i = 0; i < stationPanelRoots.Length; i++)
        {
            var p = stationPanelRoots[i]; if (p == null) continue;
            var attr = p.GetChild(7);
            _stations[i] = new StationRefs
            {
                header              = ChildText(p, 0),
                bottleneckGauge     = CacheGauge(p.GetChild(2)),
                efficiencyGauge     = CacheGauge(p.GetChild(4)),
                anomalyGauge        = CacheGauge(p.GetChild(6)),
                bottleneckShareText = ChildText(attr, 1),
                attrBars            = new AttrBarRefs[3]
            };
            BumpFontSizes(p, 15);
            for (int a = 0; a < 3; a++)
            {
                var bar = attr.GetChild(3 + a * 2);
                _stations[i].attrBars[a] = new AttrBarRefs
                {
                    featureLabel = ChildText(attr, 2 + a * 2),
                    fill         = bar.childCount > 0 ? bar.GetChild(0).GetComponent<Image>() : null,
                    valLabel     = bar.childCount > 1 ? bar.GetChild(1).GetComponent<Text>()  : null
                };
            }
        }
    }

    private void CacheSensorRowRefs()
    {
        if (stationPanelRoots == null) return;
        _sensorRows = new SensorRowRefs[stationPanelRoots.Length][];
        for (int i = 0; i < stationPanelRoots.Length; i++)
        {
            var p = stationPanelRoots[i];
            if (p == null) { _sensorRows[i] = new SensorRowRefs[0]; continue; }
            var grid = p.GetChild(9);
            _sensorRows[i] = new SensorRowRefs[grid.childCount];
            for (int s = 0; s < grid.childCount; s++)
            {
                var row = grid.GetChild(s);
                _sensorRows[i][s] = new SensorRowRefs
                {
                    sensorName = row.name.Replace("Row_", ""),
                    slider     = row.childCount > 1 ? row.GetChild(1).GetComponent<Slider>() : null,
                    valueText  = row.childCount > 2 ? row.GetChild(2).GetComponent<Text>()   : null,
                    toggle     = row.childCount > 3 ? row.GetChild(3).GetComponent<Toggle>()  : null
                };
            }
        }
    }

    private void CachePopupRefs()
    {
        Transform searchRoot = transform;
        while (searchRoot.parent != null) searchRoot = searchRoot.parent;
        var popupRoot = searchRoot.Find("StationPopupRoot");
        if (popupRoot == null)
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
                if (go.name == "StationPopupRoot") { popupRoot = go.transform; break; }
        if (popupRoot == null) { Debug.LogWarning("[DashboardAdapter] StationPopupRoot not found."); return; }
        var card          = popupRoot.GetChild(0);
        var headerRow     = card.GetChild(0);
        var scrollContent = card.GetChild(11).GetChild(0).GetChild(0);
        BumpFontSizes(card, 15);
        _popup = new PopupRefs
        {
            root      = popupRoot.gameObject,
            header    = headerRow.childCount > 0 ? headerRow.GetChild(0).GetComponent<Text>() : null,
            effGauge  = CacheGauge(card.GetChild(2)),
            bpGauge   = CacheGauge(card.GetChild(4)),
            anomGauge = CacheGauge(card.GetChild(6)),
            attrTexts = new Text[]
            {
                card.GetChild(8).GetComponent<Text>(),
                card.GetChild(9).GetComponent<Text>(),
                card.GetChild(10).GetComponent<Text>()
            },
            sensorTexts = CacheChildTexts(scrollContent.GetChild(1)),
            bioTexts    = CacheChildTexts(scrollContent.GetChild(3))
        };
    }

    private static GaugeRefs CacheGauge(Transform root) => new GaugeRefs
    {
        fill  = root.childCount > 0 ? root.GetChild(0).GetComponent<Image>() : null,
        label = root.childCount > 1 ? root.GetChild(1).GetComponent<Text>()  : null
    };
    private static Text ChildText(Transform p, int idx) => idx < p.childCount ? p.GetChild(idx).GetComponent<Text>() : null;
    private static Text[] CacheChildTexts(Transform parent)
    {
        if (parent == null) return new Text[0];
        var arr = new Text[parent.childCount];
        for (int i = 0; i < parent.childCount; i++) arr[i] = parent.GetChild(i).GetComponent<Text>();
        return arr;
    }
    private static void BumpFontSizes(Transform root, int minSize)
    {
        foreach (var t in root.GetComponentsInChildren<Text>(true))
            if (t.fontSize < minSize) t.fontSize = minSize;
    }
    private static void SetText(Text t, string v) { if (t != null) t.text = v; }
    private static void SetGauge(GaugeRefs g, float t, Color lo, Color hi, string text)
    { if (g.fill != null) { SetFill(g.fill, t, lo, hi); SetText(g.label, text); } }
    private static void SetFill(Image img, float t, Color lo, Color hi)
    {
        if (img == null) return;
        float c = Mathf.Clamp01(t);
        var rt = img.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = new Vector2(c, 1f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        img.color = Color.Lerp(lo, hi, c);
    }
    private static void ClearFill(Image img)
    {
        if (img == null) return;
        img.rectTransform.anchorMin = Vector2.zero;
        img.rectTransform.anchorMax = new Vector2(0f, 1f);
        img.rectTransform.offsetMin = img.rectTransform.offsetMax = Vector2.zero;
    }
}