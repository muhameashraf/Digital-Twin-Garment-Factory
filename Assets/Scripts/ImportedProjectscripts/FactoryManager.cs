// FactoryManager.cs
// -----------------------------------------------------------------------------
// Spawns 6 simulated sewing-machine stations, ticks their sensors every frame,
// takes one ACCUMULATED reading per station per second (rolling 30s window),
// runs all THREE ONNX models once that window is full -- efficiency regressor,
// anomaly classifier, and (since this update) the line-DEPENDENCY-aware
// bottleneck model -- and builds the entire dashboard UI in code (no manual
// Canvas/Slider setup needed in the Editor).
//
// BOTTLENECK LOGIC (changed in this update): the old single-station
// bottleneck_classifier.onnx (14 features, no notion of line position) has
// been retired. Bottleneck detection now runs through
// bottleneck_dependency_model.onnx, which was trained directly on
// is_group_bottleneck / group_rank using real upstream/downstream capacity,
// WIP, and efficiency relationships across a 6-station line. Every cycle we:
//   1. predict efficiency for all 6 live stations (efficiency_regressor.onnx)
//   2. build each station's 17 dependency features LIVE from the whole line
//      (MachineDependencyFeatures.BuildForLine -- station order = line order,
//      i.e. stations[0] is upstream of stations[1], etc.)
//   3. run bottleneck_dependency_model.onnx per station to get
//      P(this station is the line's bottleneck)
//   4. the station with the HIGHEST such probability is flagged bottleneck
// This mirrors the trained model's own logic end-to-end -- no separate
// "lowest predicted efficiency" heuristic is needed anymore, since the
// dependency model already incorporates efficiency as one of its features.
//
// SETUP IN UNITY:
//  1. Make sure WorkerModelInference is already set up (3 Model assets
//     assigned: efficiency, anomaly, bottleneckDependency) on some GameObject
//     in the scene, per the README.
//  2. Create an empty GameObject, name it "FactoryManager".
//  3. Attach this script to it.
//  4. Drag the GameObject that holds WorkerModelInference into this script's
//     "Model Runner" field in the Inspector.
//  5. Press Play. The dashboard builds itself. Gauges show placeholders for
//     the first 30 seconds while each station's rolling window fills.
//
// IMPORTANT: station order in this list now means something it didn't
// before -- _stations[i] is treated as line position seq=i+1, upstream of
// _stations[i+1]. This was implicit before (stations were independent); now
// it directly affects which neighbor's capacity/efficiency/WIP feeds into a
// station's dependency features. Reorder MachineTypes/ExperienceTiers below
// if you want a different physical line layout.
// -----------------------------------------------------------------------------

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class FactoryManager : MonoBehaviour
{
    [Header("References")]
    public WorkerModelInference modelRunner;

    [Header("Simulation")]
    public int stationCount = 6;
    public float bottleneckThreshold = 0.5f; // gates the "BOTTLENECK" label on the dependency model's own probability

    private static readonly string[] MachineTypes = { "1ND", "2OL", "4OL", "2CSL", "BT", "IR" };
    private static readonly string[] ExperienceTiers = { "New", "Developing", "Skilled", "Expert" };

    private List<SewingStationData> _stations = new List<SewingStationData>();
    private List<StationUI> _stationUIs = new List<StationUI>();
    private List<StationAccumulator> _accumulators = new List<StationAccumulator>();
    private List<WorkerBiometrics> _biometrics = new List<WorkerBiometrics>();
    private float _secondTimer; // drives the 1-reading-per-second sampling
    private int _currentBottleneckStationIndex = -1;

    // 3D floor hooks (optional -- silently skipped if floor not in scene)
    private List<Station3DVisual> _station3DVisuals = new List<Station3DVisual>();
    // last computed dependency features -- needed for attribution
    // Shared per-machine popup (built once, repopulated on open) and the
    // "Details" buttons added to each dashboard panel that open it.
    private StationPopupController _popup;
    // Global summary panel (above all station cards)
    private FactoryGlobalSummary _globalSummary;
    private List<MachineDependencyFeatures> _lastDependencyFeatures;
    private float[] _lastBottleneckProbs;
    private float[] _lastPredictedEfficiencies;
    private string[] _lastAnomalyClasses;
    private float[] _lastAnomalyProbs;
    private float _lineThroughputUnitsPerHr;

    // ---- UI element refs for one station's panel ----
    private class StationUI
    {
        public Dictionary<string, Slider> sliders = new Dictionary<string, Slider>();
        public Dictionary<string, Text> valueTexts = new Dictionary<string, Text>();
        public Dictionary<string, Toggle> autoToggles = new Dictionary<string, Toggle>();
        public Text headerText;
        public Image bottleneckFill;
        public Text bottleneckText;
        public Image efficiencyFill;
        public Text efficiencyText;
        public Image anomalyFill;
        public Text anomalyText;
        // bottleneck attribution rows (top 3 features)
        public Text bottleneckShareText;
        public Text[] attributionLabels = new Text[3];
        public Image[] attributionBars = new Image[3];
        public Text[] attributionValues = new Text[3];
        public Button detailsButton;
    }

    void Start()
    {
        if (modelRunner == null)
        {
            Debug.LogError("FactoryManager: Model Runner is not assigned in the Inspector!");
            return;
        }

        var rng = new System.Random(12345);
        for (int i = 0; i < stationCount; i++)
        {
            string name = $"Station {i + 1}";
            string machine = MachineTypes[i % MachineTypes.Length];
            string tier = ExperienceTiers[i % ExperienceTiers.Length];
            _stations.Add(SewingStationData.Create(name, machine, tier, rng));
            _accumulators.Add(new StationAccumulator());
            _biometrics.Add(new WorkerBiometrics(rng));
        }

        BuildDashboard();

        // 3D floor hooks
        for (int i = 0; i < stationCount; i++)
        {
            var stGO = GameObject.Find($"Station_{i + 1}");
            var visual = stGO != null ? stGO.GetComponent<Station3DVisual>() : null;
            if (visual != null)
            {
                visual.stationIndex = i;
                visual.factoryManager = this;
            }
            _station3DVisuals.Add(visual);
        }
        // No initial RunAllPredictions() call -- the rolling 30s window needs
        // to fill first. Gauges show "--" placeholders until then.
    }

    void Update()
    {
        float dt = Time.deltaTime;
        foreach (var station in _stations)
        {
            station.Tick(dt);
        }

        for (int i = 0; i < _biometrics.Count; i++)
        {
            _biometrics[i].Tick(dt);
        }

        // Reflect live sensor values onto sliders that are still in auto mode
        // (sliders the user switched to manual keep whatever they were set to).
        for (int i = 0; i < _stations.Count; i++)
        {
            var station = _stations[i];
            var ui = _stationUIs[i];
            foreach (var def in SewingStationData.SensorDefinitions)
            {
                var channel = station.Sensors[def.name];
                if (channel.autoSimulate)
                {
                    ui.sliders[def.name].SetValueWithoutNotify(channel.value);
                }
                ui.valueTexts[def.name].text = channel.value.ToString("F2");
            }
        }

        _secondTimer += dt;
        if (_secondTimer >= 1f)
        {
            _secondTimer = 0f;
            SampleAndPredictAllStations();
        }
    }

    private void SampleAndPredictAllStations()
    {
        // (a) one accumulative reading per machine, this second
        for (int i = 0; i < _stations.Count; i++)
        {
            _accumulators[i].RecordSecond(_stations[i]);
        }

        // (b) only predict once every station has a full rolling 30s window
        bool allWindowsFull = _accumulators.TrueForAll(a => a.HasFullWindow);
        if (!allWindowsFull) return;

        var predictedEfficiencies = new float[_stations.Count];
        var anomalyClasses = new string[_stations.Count];
        var anomalyProbs = new float[_stations.Count];
        var windowAverages = new List<Dictionary<string, float>>(_stations.Count);

        // 1) run the regressor (well-grounded, R^2=0.997) and the biometric
        //    anomaly classifier on every station's averaged window. Cache the
        //    window averages too -- the dependency feature builder needs them
        //    (capacity_per_hr, avg_cycle_min, smv, fatigue_level, etc. per
        //    station) without re-walking each accumulator's queue twice.
        for (int i = 0; i < _stations.Count; i++)
        {
            var acc = _accumulators[i];
            var station = _stations[i];

            var avg = acc.GetWindowAverages();
            windowAverages.Add(avg);

            predictedEfficiencies[i] = Mathf.Clamp(
                modelRunner.PredictEfficiency(acc.BuildRegressorInputFromWindow(modelRunner, station)),
                0f, 130f);

            var (cls, prob) = modelRunner.PredictAnomalyClass(_biometrics[i].BuildAnomalyInput());
            anomalyClasses[i] = cls;
            anomalyProbs[i] = prob;

            station.LastPredictedEfficiency = predictedEfficiencies[i];
        }

        // 2) build live line-dependency features for all 6 stations at once
        //    (upstream/downstream capacity, WIP pressure, capacity ratios,
        //    upstream efficiency) -- see MachineDependencyFeatures.cs for the
        //    exact formulas, reproduced from final_dataset_with_dependencies.csv.
        //    Station list order = line order: _stations[0] is upstream of
        //    _stations[1], etc.
        var dependencyFeatures = MachineDependencyFeatures.BuildForLine(windowAverages, predictedEfficiencies);

        // 3) run bottleneck_dependency_model.onnx per station -- this is the
        //    model actually trained on is_group_bottleneck/group_rank, so its
        //    own probability output IS the bottleneck signal now (no separate
        //    "lowest predicted efficiency" heuristic needed; efficiency is
        //    already one of its 17 inputs).
        var bottleneckProbs = modelRunner.PredictBottleneckDependencyForLine(dependencyFeatures);
        _lastDependencyFeatures = dependencyFeatures;
        _lastBottleneckProbs = bottleneckProbs;
        _lastPredictedEfficiencies = predictedEfficiencies;
        _lastAnomalyClasses = anomalyClasses;
        _lastAnomalyProbs = anomalyProbs;

        // 4) bottleneck = station with the HIGHEST dependency-model probability.
        int worstIdx = 0;
        for (int i = 1; i < bottleneckProbs.Length; i++)
        {
            if (bottleneckProbs[i] > bottleneckProbs[worstIdx]) worstIdx = i;
        }
        _currentBottleneckStationIndex = worstIdx;

        // line throughput = bottleneck station capacity * efficiency
        _lineThroughputUnitsPerHr = windowAverages[worstIdx]["capacity_per_hr"]
                                  * (predictedEfficiencies[worstIdx] / 100f);
        float beltSpeed = Mathf.Clamp(_lineThroughputUnitsPerHr / 150f, 0.05f, 1.2f);
        
        // 5) update UI
        for (int i = 0; i < _stations.Count; i++)
        {
            var ui = _stationUIs[i];
            // A station can independently clear the risk threshold even when
            // it's not THE single worst station on the line this cycle --
            // showing "normal" for a station sitting at, say, 92% bottleneck
            // probability is misleading. worstIdx still drives belt speed and
            // which station is the line's PRIMARY bottleneck, but every
            // station's own gauge now reflects its own risk honestly.
            bool overThreshold = bottleneckProbs[i] > bottleneckThreshold;
            bool isPrimaryBottleneck = (i == worstIdx) && overThreshold;
            _stations[i].LastBottleneckProbability = bottleneckProbs[i];

            UpdateGauge(ui.bottleneckFill, ui.bottleneckText, bottleneckProbs[i], 0f, 1f,
                isPrimaryBottleneck
                    ? $"BOTTLENECK ({bottleneckProbs[i]:P0})"
                    : overThreshold
                        ? $"at risk ({bottleneckProbs[i]:P0})"
                        : $"normal  [risk: {bottleneckProbs[i]:P0}]");

            UpdateGauge(ui.efficiencyFill, ui.efficiencyText, predictedEfficiencies[i], 0f, 130f,
                $"{predictedEfficiencies[i]:F1}%");

            bool isAbnormal = anomalyClasses[i] != "Normal";
            UpdateGauge(ui.anomalyFill, ui.anomalyText, anomalyProbs[i], 0f, 1f,
                isAbnormal
                    ? $"{anomalyClasses[i]} ({anomalyProbs[i]:P0})"
                    : $"Normal ({anomalyProbs[i]:P0})");

            // 3D floor indicator orbs
            if (i < _station3DVisuals.Count && _station3DVisuals[i] != null)
            {
                // relSlowness still drives the amber->red gradient for
                // non-primary stations, but isPrimaryBottleneck (not the old
                // single-station-only isBottleneck) decides the flat "this is
                // THE bottleneck" red, so a station sitting at e.g. 90% risk
                // isn't miscolored as merely-amber just because some other
                // station is at 91% this cycle.
                float relSlowness = bottleneckProbs[i] / (bottleneckProbs[worstIdx] + 1e-6f);
                _station3DVisuals[i].SetBottleneckState(isPrimaryBottleneck || overThreshold, relSlowness);
                _station3DVisuals[i].SetWorkerStatus(anomalyClasses[i], anomalyProbs[i]);
            }

            // ── bottleneck share + attribution ──────────────────────────
            float probSum = 0f;
            foreach (var p in bottleneckProbs) probSum += p;
            float share = probSum > 0.001f ? bottleneckProbs[i] / probSum * 100f : 0f;
            if (ui.bottleneckShareText != null)
                ui.bottleneckShareText.text =
                    $"Bottleneck share: {share:F1}%  (raw P = {bottleneckProbs[i]:F2})";

            if (_lastDependencyFeatures != null && i < _lastDependencyFeatures.Count &&
                bottleneckProbs[i] > 0.01f)
            {
                var impacts = BottleneckAttribution.GetTopContributors(
                    modelRunner, _lastDependencyFeatures, i, bottleneckProbs[i], 3);
                for (int r = 0; r < 3; r++)
                {
                    if (ui.attributionLabels[r] == null) break;
                    if (r < impacts.Count)
                    {
                        var imp = impacts[r];
                        ui.attributionLabels[r].text =
                            $"{imp.featureName}  [{imp.direction}]  now: {imp.currentValue:F1}";
                        float barW = Mathf.Clamp01(imp.probabilityDrop / 0.3f);
                        var brt = ui.attributionBars[r].rectTransform;
                        brt.anchorMax = new Vector2(barW, brt.anchorMax.y);
                        ui.attributionBars[r].color = Color.Lerp(
                            new Color(0.95f, 0.80f, 0.15f),
                            new Color(0.85f, 0.25f, 0.2f),
                            imp.probabilityDrop / 0.3f);
                        ui.attributionValues[r].text = $"-{imp.probabilityDrop:P0}";
                        ui.attributionLabels[r].gameObject.SetActive(true);
                        ui.attributionBars[r].transform.parent.gameObject.SetActive(true);
                    }
                    else
                    {
                        ui.attributionLabels[r].gameObject.SetActive(false);
                        ui.attributionBars[r].transform.parent.gameObject.SetActive(false);
                    }
                }
            }

// (share computed below in the attribution block)

// (attribution handled below)
        }

        // keep the popup live if one happens to be open during this cycle
        RefreshOpenPopup();

        // ── Global Summary + AI Insight ──
        if (_globalSummary != null)
        {
            var _sn = new string[_stations.Count];
            for (int si2 = 0; si2 < _stations.Count; si2++) _sn[si2] = _stations[si2].stationName;
            List<BottleneckAttribution.FeatureImpact> _pa = null;
            if (_lastDependencyFeatures != null && worstIdx < _lastDependencyFeatures.Count && bottleneckProbs[worstIdx] > 0.01f)
                _pa = BottleneckAttribution.GetTopContributors(modelRunner, _lastDependencyFeatures, worstIdx, bottleneckProbs[worstIdx], 3);
            string _ins = AIInsightGenerator.Generate(bottleneckProbs, worstIdx, _sn, predictedEfficiencies, _pa, _lastDependencyFeatures, bottleneckThreshold);
            _globalSummary.Refresh(predictedEfficiencies, bottleneckProbs, worstIdx, _sn, _ins, _lastDependencyFeatures);
        }
    }

    private void UpdateGauge(Image fill, Text label, float value, float min, float max, string displayText)
    {
        float t = Mathf.InverseLerp(min, max, value);
        var rt = fill.rectTransform;
        rt.anchorMax = new Vector2(Mathf.Clamp01(t), rt.anchorMax.y);
        fill.color = Color.Lerp(new Color(0.25f, 0.75f, 0.35f), new Color(0.85f, 0.25f, 0.2f), t);
        label.text = displayText;
    }

    /// <summary>
    /// Opens the shared popup for one station, called from either the
    /// dashboard's "View details" button or a click on that station's 3D
    /// model on the factory floor. Immediately pushes whatever data is
    /// currently available (placeholders if the 30s window hasn't filled
    /// yet) -- RefreshOpenPopup then keeps it live every second after.
    /// </summary>
    public void OpenStationPopup(int stationIndex)
    {
        if (_popup == null || stationIndex < 0 || stationIndex >= _stations.Count) return;
        _popup.Show(stationIndex);
        RefreshOpenPopup();
    }

    /// <summary>Pushes this cycle's data into the popup, if one is open. No-op otherwise.</summary>
    private void RefreshOpenPopup()
    {
        if (_popup == null || !_popup.IsOpen) return;
        int i = _popup.OpenStationIndex;
        if (i < 0 || i >= _stations.Count) return;

        var station = _stations[i];
        var biometrics = _biometrics[i];
        float predictedEfficiency = station.LastPredictedEfficiency;
        float bottleneckProbability = station.LastBottleneckProbability;
        // Same fix as the dashboard gauges: any station over threshold is
        // flagged, not just whichever single station happens to be the
        // line's worst this cycle.
        bool isLineBottleneck = bottleneckProbability > bottleneckThreshold;

        string anomalyClass = "Normal";
        float anomalyProbability = 0f;
        if (_lastAnomalyClasses != null && i < _lastAnomalyClasses.Length)
        {
            anomalyClass = _lastAnomalyClasses[i];
            anomalyProbability = _lastAnomalyProbs[i];
        }

        List<BottleneckAttribution.FeatureImpact> attribution = null;
        if (_lastDependencyFeatures != null && i < _lastDependencyFeatures.Count && bottleneckProbability > 0.01f)
        {
            attribution = BottleneckAttribution.GetTopContributors(
                modelRunner, _lastDependencyFeatures, i, bottleneckProbability, 3);
        }

        _popup.Refresh(station, biometrics, predictedEfficiency, bottleneckProbability,
            isLineBottleneck, anomalyClass, anomalyProbability, attribution);
    }

    // =========================================================================
    // Procedural UI construction
    // =========================================================================

    private void BuildDashboard()
    {
        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null)
        {
            var canvasGO = new GameObject("DashboardCanvas", typeof(RectTransform));
            canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGO.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600, 900);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            canvasGO.AddComponent<GraphicRaycaster>();
        }

        EventSystem_Compat.EnsureExists();

        // Scroll area filling the whole canvas
        GameObject scrollGO = NewUIObject("DashboardScroll", canvas.transform);
        var scrollRT = scrollGO.GetComponent<RectTransform>();
        StretchFull(scrollRT);
        var scrollRect = scrollGO.AddComponent<ScrollRect>();
        scrollGO.AddComponent<Image>().color = new Color(0.08f, 0.08f, 0.09f, 1f);
        scrollRect.horizontal = false;
        scrollRect.vertical = true;

        GameObject viewportGO = NewUIObject("Viewport", scrollGO.transform);
        StretchFull(viewportGO.GetComponent<RectTransform>());
        viewportGO.AddComponent<Image>().color = new Color(0, 0, 0, 0.01f);
        viewportGO.AddComponent<Mask>().showMaskGraphic = false;
        scrollRect.viewport = viewportGO.GetComponent<RectTransform>();

        GameObject contentGO = NewUIObject("Content", viewportGO.transform);
        var contentRT = contentGO.GetComponent<RectTransform>();
        contentRT.anchorMin = new Vector2(0, 1);
        contentRT.anchorMax = new Vector2(1, 1);
        contentRT.pivot = new Vector2(0.5f, 1f);
        var contentLayout = contentGO.AddComponent<VerticalLayoutGroup>();
        contentLayout.spacing = 14;
        contentLayout.padding = new RectOffset(14, 14, 14, 14);
        contentLayout.childForceExpandHeight = false;
        contentLayout.childForceExpandWidth = true;
        contentGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scrollRect.content = contentRT;

        for (int i = 0; i < _stations.Count; i++)
        {
            var panelUI = BuildStationPanel(contentGO.transform, _stations[i]);
            int capturedIndex = i; // avoid the classic foreach/closure capture bug
            panelUI.detailsButton.onClick.AddListener(() => OpenStationPopup(capturedIndex));
            _stationUIs.Add(panelUI);
        }


        _globalSummary = FactoryGlobalSummary.Build(contentGO.transform, stationCount);
        // One shared popup, built last so it renders on top of everything
        // else on this canvas (dashboard AND, since the canvas persists
        // across ViewToggle, the 3D floor too).
        var popupGO = new GameObject("StationPopupController");
        _popup = popupGO.AddComponent<StationPopupController>();
        _popup.Build(canvas.transform);
    }

    private StationUI BuildStationPanel(Transform parent, SewingStationData station)
    {
        var ui = new StationUI();

        GameObject panel = NewUIObject($"Panel_{station.stationName}", parent);
        panel.AddComponent<Image>().color = new Color(0.15f, 0.15f, 0.17f, 1f);
        var panelLayout = panel.AddComponent<VerticalLayoutGroup>();
        panelLayout.padding = new RectOffset(12, 12, 10, 10);
        panelLayout.spacing = 6;
        panelLayout.childForceExpandHeight = false;
        panelLayout.childForceExpandWidth = true;
        panel.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Header
        ui.headerText = CreateText(panel.transform,
            $"{station.stationName}    Machine: {station.machineType}    Tier: {station.experienceTier}",
            16, FontStyle.Bold);
        ui.headerText.GetComponent<LayoutElement>().minHeight = 30;

        // Three prediction gauges -- full width
        CreateText(panel.transform, "Bottleneck risk", 12, FontStyle.Normal);
        (ui.bottleneckFill, ui.bottleneckText) = CreateGaugeBar(panel.transform);
        CreateText(panel.transform, "Predicted efficiency", 12, FontStyle.Normal);
        (ui.efficiencyFill, ui.efficiencyText) = CreateGaugeBar(panel.transform);
        CreateText(panel.transform, "Anomaly status", 12, FontStyle.Normal);
        (ui.anomalyFill, ui.anomalyText) = CreateGaugeBar(panel.transform);

        // Bottleneck attribution section
        GameObject attrSection = NewUIObject("AttributionSection", panel.transform);
        var attrSectionLayout = attrSection.AddComponent<VerticalLayoutGroup>();
        attrSectionLayout.spacing = 3;
        attrSectionLayout.childForceExpandHeight = false;
        attrSectionLayout.childForceExpandWidth = true;
        attrSection.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        attrSection.AddComponent<Image>().color = new Color(0.12f, 0.12f, 0.15f, 1f);
        var attrSectionLE = attrSection.AddComponent<LayoutElement>();
        attrSectionLE.minHeight = 10; // grows with content

        // share header
        ui.bottleneckShareText = CreateText(attrSection.transform,
            "Bottleneck share: --", 13, FontStyle.Bold);
        ui.bottleneckShareText.color = new Color(1f, 0.82f, 0.35f);
        ui.bottleneckShareText.GetComponent<LayoutElement>().minHeight = 22;

        CreateText(attrSection.transform, "Top contributing factors:", 11, FontStyle.Italic);

        for (int r = 0; r < 3; r++)
        {
            // label row
            ui.attributionLabels[r] = CreateText(attrSection.transform, "", 11, FontStyle.Normal);
            ui.attributionLabels[r].color = new Color(0.85f, 0.85f, 0.88f);
            ui.attributionLabels[r].GetComponent<LayoutElement>().minHeight = 18;

            // mini bar
            GameObject miniBarGO = NewUIObject($"AttrBar_{r}", attrSection.transform);
            miniBarGO.AddComponent<LayoutElement>().minHeight = 16;
            miniBarGO.AddComponent<Image>().color = new Color(0.22f, 0.22f, 0.25f);

            GameObject barFill = NewUIObject("Fill", miniBarGO.transform);
            var barFillRT = barFill.GetComponent<RectTransform>();
            barFillRT.anchorMin = new Vector2(0, 0);
            barFillRT.anchorMax = new Vector2(0, 1);
            barFillRT.offsetMin = barFillRT.offsetMax = Vector2.zero;
            ui.attributionBars[r] = barFill.AddComponent<Image>();
            ui.attributionBars[r].color = new Color(0.95f, 0.70f, 0.15f);

            GameObject valLabel = NewUIObject("Val", miniBarGO.transform);
            StretchFull(valLabel.GetComponent<RectTransform>());
            ui.attributionValues[r] = valLabel.AddComponent<Text>();
            ui.attributionValues[r].font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            ui.attributionValues[r].fontSize = 11;
            ui.attributionValues[r].color = Color.white;
            ui.attributionValues[r].alignment = TextAnchor.MiddleRight;
            ui.attributionValues[r].text = "";
        }

        // Sensor grid (two columns, sized for 1600-wide reference canvas)
        CreateText(panel.transform, "Live sensors  (slider = manual | toggle = auto)", 10, FontStyle.Italic);
        GameObject gridGO = NewUIObject("SensorGrid", panel.transform);
        int rows = Mathf.CeilToInt(SewingStationData.SensorDefinitions.Length / 2f);
        gridGO.AddComponent<LayoutElement>().minHeight = rows * 27f + 4f;
        var grid = gridGO.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(766, 24);
        grid.spacing = new Vector2(8, 3);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 2;

        foreach (var def in SewingStationData.SensorDefinitions)
            BuildSensorRow(gridGO.transform, station, def.name, def.min, def.max, ui);

        // "Details" button -- opens the shared popup for this exact station.
        // Captured by index further down once we know this panel's position
        // in _stations (BuildDashboard adds panels in station order, so the
        // index is simply the loop variable there); we resolve it lazily via
        // a name lookup instead of capturing a loop variable here, since this
        // method doesn't receive the index directly.
        GameObject detailsBtnGO = NewUIObject("DetailsButton", panel.transform);
        detailsBtnGO.AddComponent<LayoutElement>().minHeight = 26;
        var detailsImg = detailsBtnGO.AddComponent<Image>();
        detailsImg.color = new Color(0.22f, 0.35f, 0.55f, 1f);
        ui.detailsButton = detailsBtnGO.AddComponent<Button>();
        var detailsLabel = CreateText(detailsBtnGO.transform, "View details", 12, FontStyle.Bold);
        StretchFull(detailsLabel.GetComponent<RectTransform>());
        detailsLabel.alignment = TextAnchor.MiddleCenter;

        return ui;
    }

    private void BuildSensorRow(Transform parent, SewingStationData station, string featureName, float min, float max, StationUI ui)
    {
        GameObject row = NewUIObject($"Row_{featureName}", parent);
        var rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 4;
        rowLayout.childForceExpandWidth = false;
        rowLayout.childAlignment = TextAnchor.MiddleLeft;

        Text label = CreateText(row.transform, featureName, 11, FontStyle.Normal);
        label.GetComponent<LayoutElement>().minWidth = 110;
        label.alignment = TextAnchor.MiddleLeft;

        Slider slider = CreateSlider(row.transform, min, max, station.Sensors[featureName].value);
        slider.GetComponent<LayoutElement>().flexibleWidth = 1f;
        slider.onValueChanged.AddListener(v =>
        {
            station.Sensors[featureName].value = v;
            ui.valueTexts[featureName].text = v.ToString("F2");
        });

        Text valueText = CreateText(row.transform, station.Sensors[featureName].value.ToString("F2"), 11, FontStyle.Normal);
        valueText.GetComponent<LayoutElement>().minWidth = 46;

        Toggle autoToggle = CreateToggle(row.transform, true);
        autoToggle.GetComponent<LayoutElement>().minWidth = 22;
        autoToggle.onValueChanged.AddListener(isOn => station.Sensors[featureName].autoSimulate = isOn);

        ui.sliders[featureName] = slider;
        ui.valueTexts[featureName] = valueText;
        ui.autoToggles[featureName] = autoToggle;
    }

    // ---------------------------- low-level UI helpers ----------------------------

    private GameObject NewUIObject(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    private void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private Text CreateText(Transform parent, string content, int fontSize, FontStyle style)
    {
        GameObject go = NewUIObject("Text", parent);
        go.AddComponent<LayoutElement>();
        var text = go.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.color = Color.white;
        text.text = content;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    private Slider CreateSlider(Transform parent, float min, float max, float startValue)
    {
        GameObject sliderGO = NewUIObject("Slider", parent);
        sliderGO.AddComponent<LayoutElement>().minHeight = 18;
        var rt = sliderGO.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(0, 18);

        var slider = sliderGO.AddComponent<Slider>();

        GameObject bg = NewUIObject("Background", sliderGO.transform);
        StretchFull(bg.GetComponent<RectTransform>());
        bg.AddComponent<Image>().color = new Color(0.3f, 0.3f, 0.33f, 1f);

        GameObject fillArea = NewUIObject("Fill Area", sliderGO.transform);
        StretchFull(fillArea.GetComponent<RectTransform>());
        GameObject fill = NewUIObject("Fill", fillArea.transform);
        var fillImg = fill.AddComponent<Image>();
        fillImg.color = new Color(0.3f, 0.55f, 0.85f, 1f);
        var fillRT = fill.GetComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0, 0);
        fillRT.anchorMax = new Vector2(0, 1);
        fillRT.offsetMin = Vector2.zero;
        fillRT.offsetMax = Vector2.zero;
        slider.fillRect = fillRT;

        GameObject handleArea = NewUIObject("Handle Slide Area", sliderGO.transform);
        StretchFull(handleArea.GetComponent<RectTransform>());
        GameObject handle = NewUIObject("Handle", handleArea.transform);
        var handleImg = handle.AddComponent<Image>();
        handleImg.color = Color.white;
        var handleRT = handle.GetComponent<RectTransform>();
        handleRT.sizeDelta = new Vector2(10, 0);
        slider.handleRect = handleRT;
        slider.targetGraphic = handleImg;

        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = startValue;
        return slider;
    }

    private Toggle CreateToggle(Transform parent, bool startOn)
    {
        GameObject toggleGO = NewUIObject("Toggle", parent);
        toggleGO.AddComponent<LayoutElement>().minHeight = 18;
        var rt = toggleGO.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(18, 18);

        var toggle = toggleGO.AddComponent<Toggle>();

        GameObject bg = NewUIObject("Background", toggleGO.transform);
        StretchFull(bg.GetComponent<RectTransform>());
        bg.AddComponent<Image>().color = new Color(0.3f, 0.3f, 0.33f, 1f);

        GameObject check = NewUIObject("Checkmark", bg.transform);
        var checkRT = check.GetComponent<RectTransform>();
        checkRT.anchorMin = new Vector2(0.2f, 0.2f);
        checkRT.anchorMax = new Vector2(0.8f, 0.8f);
        checkRT.offsetMin = Vector2.zero;
        checkRT.offsetMax = Vector2.zero;
        var checkImg = check.AddComponent<Image>();
        checkImg.color = new Color(0.3f, 0.85f, 0.4f, 1f);

        toggle.graphic = checkImg;
        toggle.targetGraphic = bg.GetComponent<Image>();
        toggle.isOn = startOn;
        return toggle;
    }

    /// <summary>Background + colored fill bar + numeric label, used for both gauges.</summary>
        // ── Public accessors for GamifiedFloorHUD / DualDisplayManager ─────
    public float[]  LastPredictedEfficiencies => _lastPredictedEfficiencies;
    public float[]  LastBottleneckProbs        => _lastBottleneckProbs;
    public string[] LastAnomalyClasses         => _lastAnomalyClasses;
    public float[]  LastAnomalyProbs           => _lastAnomalyProbs;
    public int      CurrentBottleneckIndex     => _currentBottleneckStationIndex;
    public float    LineThroughputUnitsPerHr   => _lineThroughputUnitsPerHr;

    public SewingStationData GetStation(int i) =>
        (i >= 0 && i < _stations.Count) ? _stations[i] : null;
    public WorkerBiometrics GetBiometrics(int i) =>
        (i >= 0 && i < _biometrics.Count) ? _biometrics[i] : null;

private (Image fill, Text label) CreateGaugeBar(Transform parent)
    {
        GameObject barGO = NewUIObject("GaugeBar", parent);
        barGO.AddComponent<LayoutElement>().minHeight = 28;
        var rt = barGO.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(0, 26);
        barGO.AddComponent<Image>().color = new Color(0.25f, 0.25f, 0.28f, 1f);

        GameObject fillGO = NewUIObject("Fill", barGO.transform);
        var fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0, 0);
        fillRT.anchorMax = new Vector2(0, 1);
        fillRT.offsetMin = Vector2.zero;
        fillRT.offsetMax = Vector2.zero;
        var fillImg = fillGO.AddComponent<Image>();
        fillImg.color = new Color(0.3f, 0.75f, 0.35f, 1f);

        GameObject labelGO = NewUIObject("Label", barGO.transform);
        StretchFull(labelGO.GetComponent<RectTransform>());
        var label = labelGO.AddComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 13;
        label.color = Color.white;
        label.alignment = TextAnchor.MiddleCenter;
        label.text = "--";

        return (fillImg, label);
    }
}

// Minimal helper to make sure an EventSystem exists so sliders/toggles can receive input,
// without requiring the user to manually add one via GameObject > UI > Event System.
// Uses the new Input System's UI module since this project has Active Input Handling
// set to "Input System Package" (see the earlier Input fix for ExampleCaller.cs).
// If your project uses the legacy Input Manager instead, replace
// InputSystemUIInputModule with UnityEngine.EventSystems.StandaloneInputModule below.
public static class EventSystem_Compat
{
    public static void EnsureExists()
    {
        if (UnityEngine.EventSystems.EventSystem.current == null)
        {
            var go = new GameObject("EventSystem");
            go.AddComponent<UnityEngine.EventSystems.EventSystem>();
            go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        }
    }
}
