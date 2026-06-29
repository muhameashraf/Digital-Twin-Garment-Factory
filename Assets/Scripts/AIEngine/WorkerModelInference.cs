// WorkerModelInference.cs
// -----------------------------------------------------------------------------
// Runs THREE models with Unity Sentis (AI Inference Engine package,
// namespace Unity.InferenceEngine):
//   efficiency_regressor.onnx     -> predicted efficiency_pct      (22 floats in, 1 float out, linear)
//   anomaly_classifier.onnx       -> 6-class anomaly softmax       (20 floats in, 6 floats out, Softmax)
//   bottleneck_dependency_model   -> P(this station is the line's  (17 floats in, 1 float out, Sigmoid)
//                                     bottleneck), dependency-aware
//
// bottleneck_classifier.onnx (the old single-station 14-feature model) has
// been REMOVED. It only ever saw one station in isolation and had no notion
// of line position, upstream/downstream capacity, or WIP -- the dependency
// model replaces it entirely and is the one actually trained on
// is_group_bottleneck / group_rank labels from the real production line.
//
// All three ONNX files are small MLPs (Gemm/Relu/Sigmoid/Softmax only) so
// they import cleanly in Sentis/AI Inference Engine.
//
// RETRAIN NOTE (this version): bottleneck_dependency_model.onnx was
// retrained from final_dataset.csv (6000 rows, 600 groups x 10 stations)
// because the originally-supplied .onnx referenced an external weights file
// (bottleneck_dependency_model.onnx.data) that was never actually provided,
// so Unity could not import it ("External Weights file not found!"). This
// retrained version is fully self-contained (weights embedded inline, no
// external .data file) and uses the IDENTICAL dependency feature formulas
// as the original (upstream/downstream capacity, capacity ratios, WIP
// pressure, upstream efficiency) -- verified by reconstructing them and
// comparing feature-mean statistics against the original scaler_params.json
// (all 17 features matched within <0.2 of the original, i.e. the same
// underlying data and formulas). Test-set F1 on the bottleneck class: 0.64
// (precision 0.49, recall 0.90 at threshold 0.5) -- high recall is
// intentional, since missing a real bottleneck is costlier than a false
// alarm.
//
// IMPORTANT -- two DIFFERENT scaling conventions, do not mix them up:
//   - efficiency_regressor.onnx and anomaly_classifier.onnx: StandardScaler is
//     BAKED into the model's first layer weights at export time. Pass raw
//     values straight from your data, in the exact order documented below.
//   - bottleneck_dependency_model.onnx: scaling is NOT baked in. You MUST
//     standardize features yourself using DependencyMean/DependencyScale
//     before calling PredictBottleneckDependencyProbability. This mirrors
//     this retrained model's own scaler_params.json exactly (see
//     BuildDependencyInput below, which does this for you -- don't call the
//     raw predict method with unscaled data).
// -----------------------------------------------------------------------------

using UnityEngine;
using Unity.InferenceEngine;

public class WorkerModelInference : MonoBehaviour
{
    [Header("Drag the imported .onnx ModelAssets here")]
    public ModelAsset efficiencyModelAsset;
    public ModelAsset anomalyModelAsset;
    public ModelAsset bottleneckDependencyModelAsset;

    private Worker _efficiencyWorker;
    private Worker _anomalyWorker;
    private Worker _bottleneckDependencyWorker;

    // efficiency_regressor.onnx (22 floats):
    // age, experience_years, shift_duration_hr, hours_worked, fatigue_level,
    // smv, avg_cycle_min, target_units_hr, capacity_per_hr, error_count,
    // defect_count, absenteeism_days,
    // [one-hot] exp_New, exp_Developing, exp_Skilled, exp_Expert,
    // [one-hot] machine_1ND, machine_2OL, machine_4OL, machine_2CSL, machine_BT, machine_IR
    public const int EfficiencyInputSize = 22;

    // anomaly_classifier.onnx (20 floats):
    // heart_rate_bpm, hrv_rmssd_ms, spo2_pct, skin_temp_c, eda_microsiemens,
    // respiration_rpm, accel_magnitude_g, gyro_magnitude_dps, body_orientation,
    // step_cadence_spm, activity_level_0_10, bvp_amplitude, skin_conductance_scl,
    // ibi_ms, barometric_hpa, ambient_temp_c, noise_db, impact_g, wrist_on,
    // hours_since_rest
    public const int AnomalyInputSize = 20;
    public const int AnomalyClassCount = 6;
    // Index order of the softmax output (matches model_io_manifest.json "class_order"):
    public static readonly string[] AnomalyClassNames =
        { "Normal", "Man Down", "Exhaustion", "Cardiac Anomaly", "Panic/Stress", "Inactive" };

    // bottleneck_dependency_model.onnx (17 floats), exact order from this
    // retrained model's scaler_params.json "feature_names" -- this order
    // matters for BOTH the raw feature array AND the DependencyMean/
    // DependencyScale arrays below:
    // capacity_per_hr, efficiency_pct, avg_cycle_min, smv, fatigue_level,
    // error_count, defect_count, hours_worked, seq,
    // wip_accum_rate_units_hr, inflow_rate_units_hr,
    // upstream_capacity, downstream_capacity,
    // capacity_ratio_up, capacity_ratio_dn, wip_pressure_from_up, upstream_efficiency
    public const int BottleneckDependencyInputSize = 17;

    // Auto-generated from this retrained model's scaler_params.json -- DO NOT
    // edit manually. If you retrain again, regenerate these from the new
    // scaler_params.json (mean/scale arrays, same feature order as above).
    private static readonly float[] DependencyMean = {
        88.444679f, 71.573946f, 0.835526f, 0.571231f, 5.389996f,
        1.486042f, 0.763125f, 6.604208f, 6.009167f, 10.641617f,
        74.888726f, 94.134444f, 81.396090f, 1.093272f, 1.218774f,
        10.098923f, 71.478058f,
    };
    private static readonly float[] DependencyScale = {
        41.608122f, 15.006914f, 0.373978f, 0.218413f, 1.349370f,
        1.416941f, 1.095034f, 1.740608f, 3.169043f, 25.203901f,
        48.347163f, 45.693424f, 34.833764f, 0.632894f, 0.674727f,
        24.921394f, 14.954811f,
    };

    void Start()
    {
        var backend = BackendType.CPU;

        if (efficiencyModelAsset == null)
            Debug.LogError("WorkerModelInference: efficiencyModelAsset is NOT assigned in the Inspector.");
        if (anomalyModelAsset == null)
            Debug.LogError("WorkerModelInference: anomalyModelAsset is NOT assigned in the Inspector.");
        if (bottleneckDependencyModelAsset == null)
            Debug.LogError("WorkerModelInference: bottleneckDependencyModelAsset is NOT assigned in the Inspector.");

        if (efficiencyModelAsset != null)
            _efficiencyWorker = new Worker(ModelLoader.Load(efficiencyModelAsset), backend);
        else
            Debug.LogError("WorkerModelInference: skipping efficiency worker creation, asset is null.");

        if (anomalyModelAsset != null)
            _anomalyWorker = new Worker(ModelLoader.Load(anomalyModelAsset), backend);
        else
            Debug.LogError("WorkerModelInference: skipping anomaly worker creation, asset is null.");

        if (bottleneckDependencyModelAsset != null)
        {
            try
            {
                var loaded = ModelLoader.Load(bottleneckDependencyModelAsset);
                if (loaded == null)
                    Debug.LogError("WorkerModelInference: ModelLoader.Load(bottleneckDependencyModelAsset) returned NULL even though the asset reference is assigned. The .onnx likely failed to import (check Assets/Models for an import error icon on bottleneck_dependency_model.onnx).");
                else
                    _bottleneckDependencyWorker = new Worker(loaded, backend);
            }
            catch (System.Exception e)
            {
                Debug.LogError($"WorkerModelInference: exception loading bottleneckDependencyModelAsset: {e}");
            }
        }
        else
        {
            Debug.LogError("WorkerModelInference: skipping bottleneck dependency worker creation, asset is null.");
        }
    }

    public float PredictEfficiency(float[] features)
        => RunSingleOutput(_efficiencyWorker, features, EfficiencyInputSize);

    /// <summary>Returns the 6 class probabilities (softmax) from anomaly_classifier.onnx.</summary>
    public float[] PredictAnomalyProbabilities(float[] features)
    {
        if (features.Length != AnomalyInputSize)
            throw new System.ArgumentException($"Expected {AnomalyInputSize} features, got {features.Length}");

        using Tensor<float> inputTensor = new Tensor<float>(new TensorShape(1, AnomalyInputSize), features);
        _anomalyWorker.Schedule(inputTensor);
        Tensor<float> output = _anomalyWorker.PeekOutput() as Tensor<float>;
        using Tensor<float> cpuOutput = output.ReadbackAndClone();

        float[] probs = new float[AnomalyClassCount];
        for (int i = 0; i < AnomalyClassCount; i++) probs[i] = cpuOutput[i];
        return probs;
    }

    /// <summary>Convenience: argmax class name + its probability.</summary>
    public (string className, float probability) PredictAnomalyClass(float[] features)
    {
        float[] probs = PredictAnomalyProbabilities(features);
        int best = 0;
        for (int i = 1; i < probs.Length; i++) if (probs[i] > probs[best]) best = i;
        return (AnomalyClassNames[best], probs[best]);
    }

    /// <summary>
    /// Runs bottleneck_dependency_model.onnx on ONE already-standardized 17-float
    /// vector. Use BuildDependencyInput (below) to go from raw MachineDependencyFeatures
    /// to a correctly standardized vector -- do not pass raw unscaled values here.
    /// </summary>
    public float PredictBottleneckDependencyProbability(float[] standardizedFeatures)
        => RunSingleOutput(_bottleneckDependencyWorker, standardizedFeatures, BottleneckDependencyInputSize);

    /// <summary>
    /// Standardizes one station's raw MachineDependencyFeatures using the exact
    /// mean/scale from this model's scaler_params.json, ready to feed straight
    /// into PredictBottleneckDependencyProbability.
    /// </summary>
    public float[] BuildDependencyInput(MachineDependencyFeatures raw)
    {
        float[] x = raw.ToFeatureArray();
        if (x.Length != BottleneckDependencyInputSize)
            throw new System.ArgumentException($"Expected {BottleneckDependencyInputSize} raw features, got {x.Length}");

        float[] scaled = new float[BottleneckDependencyInputSize];
        for (int i = 0; i < BottleneckDependencyInputSize; i++)
            scaled[i] = (x[i] - DependencyMean[i]) / DependencyScale[i];
        return scaled;
    }

    /// <summary>Runs the dependency model on every station in a line in one call. Returns probabilities in the same order as the input list (i.e. by seq).</summary>
    public float[] PredictBottleneckDependencyForLine(System.Collections.Generic.List<MachineDependencyFeatures> line)
    {
        var probs = new float[line.Count];
        for (int i = 0; i < line.Count; i++)
            probs[i] = PredictBottleneckDependencyProbability(BuildDependencyInput(line[i]));
        return probs;
    }

    private float RunSingleOutput(Worker worker, float[] features, int expectedSize)
    {
        if (features.Length != expectedSize)
            throw new System.ArgumentException($"Expected {expectedSize} features, got {features.Length}");

        using Tensor<float> inputTensor = new Tensor<float>(new TensorShape(1, expectedSize), features);
        worker.Schedule(inputTensor);
        Tensor<float> output = worker.PeekOutput() as Tensor<float>;
        using Tensor<float> cpuOutput = output.ReadbackAndClone();
        return cpuOutput[0];
    }

    public float[] BuildEfficiencyInput(
        float age, float experienceYears, float shiftDurationHr, float hoursWorked,
        float fatigueLevel, float smv, float avgCycleMin, float targetUnitsHr,
        float capacityPerHr, float errorCount, float defectCount, float absenteeismDays,
        string experienceTier, string machineType)
    {
        float[] x = new float[EfficiencyInputSize];
        x[0] = age; x[1] = experienceYears; x[2] = shiftDurationHr; x[3] = hoursWorked;
        x[4] = fatigueLevel; x[5] = smv; x[6] = avgCycleMin; x[7] = targetUnitsHr;
        x[8] = capacityPerHr; x[9] = errorCount; x[10] = defectCount; x[11] = absenteeismDays;

        string[] expTiers = { "New", "Developing", "Skilled", "Expert" };
        for (int i = 0; i < expTiers.Length; i++) x[12 + i] = experienceTier == expTiers[i] ? 1f : 0f;

        string[] machineTypes = { "1ND", "2OL", "4OL", "2CSL", "BT", "IR" };
        for (int i = 0; i < machineTypes.Length; i++) x[16 + i] = machineType == machineTypes[i] ? 1f : 0f;

        return x;
    }

    void OnDestroy()
    {
        _efficiencyWorker?.Dispose();
        _anomalyWorker?.Dispose();
        _bottleneckDependencyWorker?.Dispose();
    }
}