// SimulationManager.cs
// -----------------------------------------------------------------------
// Drives the 6-station simulation and AI inference pipeline.
// Replaces FactoryManager from the original project with ALL UI-building
// code removed. This script owns only data + inference; the dashboard
// (whatever scene it lives in) subscribes to the events below and
// updates its own pre-built UI elements.
//
// Attach to the _AppCore persistent GameObject in Scene_Bootstrapper so
// it survives all scene transitions (DontDestroyOnLoad is inherited from
// _AppCore's own AppStateManager behaviour).
//
// Active in TWO modes:
//   Demo mode   -- self-contained; SewingStationData drifts autonomously
//   Online modes -- MQTT/HTTPS data is injected via InjectLiveStationData()
//                   and the same AI pipeline runs on it
// -----------------------------------------------------------------------

using System.Collections.Generic;
using UnityEngine;

public class SimulationManager : MonoBehaviour
{
    // ── Singleton ─────────────────────────────────────────────────────
    public static SimulationManager Instance { get; private set; }

    // ── Inspector ─────────────────────────────────────────────────────
    [Header("References")]
    [Tooltip("Drag the _AppCore GameObject (which holds WorkerModelInference).")]
    public WorkerModelInference modelRunner;

    [Header("Simulation")]
    public int   stationCount        = 6;
    public float bottleneckThreshold = 0.5f;

    // ── Result payload broadcast each prediction cycle ─────────────────
    public struct CycleResult
    {
        public float[]  PredictedEfficiencies;  // [stationCount]
        public float[]  BottleneckProbs;         // [stationCount]
        public string[] AnomalyClasses;          // [stationCount]
        public float[]  AnomalyProbs;            // [stationCount]
        public int      PrimaryBottleneckIndex;
        public float    LineThroughputUnitsPerHr;
        public string   AIInsight;
        public List<MachineDependencyFeatures> DependencyFeatures;
        public List<BottleneckAttribution.FeatureImpact> PrimaryAttribution; // top 3 for primary
    }

    // Subscribe to this from any scene to receive prediction results.
    // Fired every ~1 second once the 30s warmup window is full.
    public static event System.Action<CycleResult> OnCycleComplete;

    // ── Private state ─────────────────────────────────────────────────
    private static readonly string[] MachineTypes      = { "1ND", "2OL", "4OL", "2CSL", "BT", "IR" };
    private static readonly string[] ExperienceTiers   = { "New", "Developing", "Skilled", "Expert" };

    private List<SewingStationData>    _stations    = new List<SewingStationData>();
    private List<StationAccumulator>   _accumulators= new List<StationAccumulator>();
    private List<WorkerBiometrics>     _biometrics  = new List<WorkerBiometrics>();

    // Cached last results -- accessible from other scripts without waiting for the next event
    private float[]  _lastPredictedEfficiencies;
    private float[]  _lastBottleneckProbs;
    private string[] _lastAnomalyClasses;
    private float[]  _lastAnomalyProbs;
    private int      _currentBottleneckIndex = -1;
    private float    _lineThroughputUnitsPerHr;
    private List<MachineDependencyFeatures> _lastDependencyFeatures;

    private float _secondTimer;
    private bool  _isRunning;

    // ── Public accessors ──────────────────────────────────────────────
    public float[]  LastPredictedEfficiencies => _lastPredictedEfficiencies;
    public float[]  LastBottleneckProbs       => _lastBottleneckProbs;
    public string[] LastAnomalyClasses        => _lastAnomalyClasses;
    public float[]  LastAnomalyProbs          => _lastAnomalyProbs;
    public int      CurrentBottleneckIndex    => _currentBottleneckIndex;
    public float    LineThroughputUnitsPerHr  => _lineThroughputUnitsPerHr;
    public int      StationCount              => _stations.Count;

    public SewingStationData GetStation(int i)
        => (i >= 0 && i < _stations.Count) ? _stations[i] : null;
    public WorkerBiometrics GetBiometrics(int i)
        => (i >= 0 && i < _biometrics.Count) ? _biometrics[i] : null;

    // ── Lifecycle ─────────────────────────────────────────────────────

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void Start()
    {
        if (modelRunner == null)
        {
            Debug.LogError("[SimulationManager] modelRunner is not assigned. Drag WorkerModelInference here.");
            return;
        }

        InitialiseStations();
        _isRunning = true;
        Debug.Log($"[SimulationManager] Initialised {stationCount} stations. " +
                  $"Predictions begin after {StationAccumulator.WindowSeconds}s warmup.");
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ── Per-frame update ──────────────────────────────────────────────

    private void Update()
    {
        if (!_isRunning || modelRunner == null) return;

        float dt = Time.deltaTime;

        // Tick sensor drift on every station and its biometrics
        for (int i = 0; i < _stations.Count; i++)
        {
            _stations[i].Tick(dt);
            _biometrics[i].Tick(dt);
        }

        // Sample once per second, then attempt inference
        _secondTimer += dt;
        if (_secondTimer >= 1f)
        {
            _secondTimer = 0f;
            SampleAndPredict();
        }
    }

    // ── Public API for Live-mode data injection ───────────────────────

    /// <summary>
    /// Injects live sensor values from MQTT/HTTPS into a station's SewingStationData
    /// so the AI models can run on real data instead of simulated drift.
    /// Call this from MqttMachineReceiver or a future HttpsConnectionManager
    /// whenever a new payload arrives for stationIndex.
    ///
    /// Only updates the fields that your MQTT payload actually contains;
    /// the rest continue drifting from simulation as fallback values.
    /// Extend this method when your MQTT schema adds more fields.
    /// </summary>
    public void InjectLiveStationData(int stationIndex, LiveStationPayload payload)
    {
        if (stationIndex < 0 || stationIndex >= _stations.Count) return;
        var station = _stations[stationIndex];

        // Current live fields: totalFinished maps to capacity_per_hr (units produced),
        // efficiency maps to the efficiency sensor, wip maps to wip-related sensors.
        // This mapping will grow when MachineData schema expands in Step 7.
        if (payload.HasEfficiency && station.Sensors.ContainsKey("capacity_per_hr"))
        {
            // Efficiency (0-100) inversely suggests cycle time; blend into sensor
            // A higher efficiency -> lower avg cycle time (rough heuristic until Step 7)
            float effNorm = Mathf.Clamp01(payload.Efficiency / 100f);
            var capCh = station.Sensors["capacity_per_hr"];
            capCh.value = Mathf.Lerp(capCh.min, capCh.max, effNorm);
            capCh.autoSimulate = false; // lock to live value until next inject
        }

        if (payload.HasWip && station.Sensors.ContainsKey("workload"))
        {
            var wlCh = station.Sensors["workload"];
            // WIP > 0 increases workload pressure; clamp to sensor range
            wlCh.value = Mathf.Clamp(1f + payload.Wip * 0.3f, wlCh.min, wlCh.max);
            wlCh.autoSimulate = false;
        }

        // Re-enable auto-simulate for fields not in this payload so they
        // continue drifting as reasonable fallbacks
    }

    /// <summary>Payload from MQTT/HTTPS for one station. Fields are optional (HasX = false if absent).</summary>
    public struct LiveStationPayload
    {
        public bool  HasEfficiency;
        public float Efficiency;    // 0-100 %
        public bool  HasWip;
        public float Wip;           // work in progress units
        public bool  HasTotalFinished;
        public int   TotalFinished;
        // Add more fields here as MachineData schema grows (Step 7)
    }

    // ── Inference pipeline ────────────────────────────────────────────

private void SampleAndPredict()
    {
        for (int i = 0; i < _stations.Count; i++)
            _accumulators[i].RecordSecond(_stations[i]);

        if (!_accumulators.TrueForAll(a => a.HasFullWindow)) return;

        var predictedEfficiencies = new float[_stations.Count];
        var anomalyClasses        = new string[_stations.Count];
        var anomalyProbs          = new float[_stations.Count];
        var windowAverages        = new List<Dictionary<string, float>>(_stations.Count);

        for (int i = 0; i < _stations.Count; i++)
        {
            var avg = _accumulators[i].GetWindowAverages();
            windowAverages.Add(avg);
            predictedEfficiencies[i] = Mathf.Clamp(
                modelRunner.PredictEfficiency(
                    _accumulators[i].BuildRegressorInputFromWindow(modelRunner, _stations[i])),
                0f, 130f);
            var (cls, prob) = modelRunner.PredictAnomalyClass(_biometrics[i].BuildAnomalyInput());
            anomalyClasses[i] = cls;
            anomalyProbs[i]   = prob;
            _stations[i].LastPredictedEfficiency = predictedEfficiencies[i];
        }

        var depFeatures     = MachineDependencyFeatures.BuildForLine(windowAverages, predictedEfficiencies);
        var bottleneckProbs = modelRunner.PredictBottleneckDependencyForLine(depFeatures);

        int worstIdx = 0;
        for (int i = 1; i < bottleneckProbs.Length; i++)
            if (bottleneckProbs[i] > bottleneckProbs[worstIdx]) worstIdx = i;

        float throughput = windowAverages[worstIdx]["capacity_per_hr"]
                         * (predictedEfficiencies[worstIdx] / 100f);

        for (int i = 0; i < _stations.Count; i++)
            _stations[i].LastBottleneckProbability = bottleneckProbs[i];

        List<BottleneckAttribution.FeatureImpact> primaryAttribution = null;
        if (bottleneckProbs[worstIdx] > 0.01f)
            primaryAttribution = BottleneckAttribution.GetTopContributors(
                modelRunner, depFeatures, worstIdx, bottleneckProbs[worstIdx], 3);

        var stationNames = new string[_stations.Count];
        for (int i = 0; i < _stations.Count; i++) stationNames[i] = _stations[i].stationName;
        string insight = AIInsightGenerator.Generate(
            bottleneckProbs, worstIdx, stationNames,
            predictedEfficiencies, primaryAttribution, depFeatures, bottleneckThreshold);

        _lastPredictedEfficiencies = predictedEfficiencies;
        _lastBottleneckProbs       = bottleneckProbs;
        _lastAnomalyClasses        = anomalyClasses;
        _lastAnomalyProbs          = anomalyProbs;
        _lastDependencyFeatures    = depFeatures;
        _currentBottleneckIndex    = worstIdx;
        _lineThroughputUnitsPerHr  = throughput;

        // Sync AI results back into MachineData.Registry so Live_scene InfoUI stays current
        SyncToMachineDataRegistry(predictedEfficiencies, bottleneckProbs);

        OnCycleComplete?.Invoke(new CycleResult
        {
            PredictedEfficiencies    = predictedEfficiencies,
            BottleneckProbs          = bottleneckProbs,
            AnomalyClasses           = anomalyClasses,
            AnomalyProbs             = anomalyProbs,
            PrimaryBottleneckIndex   = worstIdx,
            LineThroughputUnitsPerHr = throughput,
            AIInsight                = insight,
            DependencyFeatures       = depFeatures,
            PrimaryAttribution       = primaryAttribution,
        });

        Debug.Log($"[SimulationManager] Cycle: bottleneck=Station {worstIdx + 1} " +
                  $"(P={bottleneckProbs[worstIdx]:P0}) | throughput={throughput:F0} units/hr");
    }

    // ── Station initialisation ────────────────────────────────────────

private void InitialiseStations()
    {
        _stations.Clear();
        _accumulators.Clear();
        _biometrics.Clear();

        var rng = new System.Random(12345);
        for (int i = 0; i < stationCount; i++)
        {
            string machine = MachineTypes[i % MachineTypes.Length];
            string tier    = ExperienceTiers[i % ExperienceTiers.Length];
            _stations.Add(SewingStationData.Create($"Station {i + 1}", machine, tier, rng));
            _accumulators.Add(new StationAccumulator());
            _biometrics.Add(new WorkerBiometrics(rng));
        }
    }

    /// <summary>
    /// Pushes AI cycle results back into MachineData.Registry so the Live_scene
    /// 3D info panels (MachineInfoUI) reflect the same predicted efficiency and
    /// bottleneck status without needing a second event subscription.
    /// Station IDs are assumed to be ST-01 through ST-06.
    /// </summary>
    private void SyncToMachineDataRegistry(float[] efficiencies, float[] bpProbs)
    {
        for (int i = 0; i < _stations.Count; i++)
        {
            string stId = $"ST-0{i + 1}";
            if (!MachineData.Registry.TryGetValue(stId, out var machine)) continue;
            if (machine.config == null) continue;

            machine.config.totalFinished = _stations[i].TotalFinished;
            machine.config.efficiency    = i < efficiencies.Length ? efficiencies[i] : 0f;
            machine.config.operationType = _stations[i].machineType;
            machine.config.style         = _stations[i].experienceTier;

            float bp = i < bpProbs.Length ? bpProbs[i] : 0f;
            machine.status = bp > 0.6f ? "Fault" : bp > 0.3f ? "Idle" : "Running";

            if (machine.infoUI != null && machine.infoUI.gameObject.activeSelf)
                machine.infoUI.UpdateData(machine);
        }
    }
}
