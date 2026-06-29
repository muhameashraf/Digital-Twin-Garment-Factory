// StationAccumulator.cs
// -----------------------------------------------------------------------------
// Implements the "accumulative" reading scheme:
//   - every 1 second, take ONE snapshot of every sensor for EACH station
//   - keep a rolling window of the last 30 such snapshots per station
//     (so each station holds a 30s x 18-sensor history, refreshed once/sec)
//   - the cumulative error/defect counters keep growing across the whole run
//     (true running totals, never reset), while the 30s window is used to
//     produce the *averaged* feature vector that feeds efficiency_regressor.onnx
//     (this smooths out one noisy 1-second reading and matches how the
//     training data was aggregated per worker-shift) and, since the recent
//     update, also feeds the line-dependency feature builder for
//     bottleneck_dependency_model.onnx (see MachineDependencyFeatures.cs).
//
// NOTE: bottleneck_classifier.onnx (the old single-station 14-feature model)
// has been retired in favor of bottleneck_dependency_model.onnx, which is
// fed via MachineDependencyFeatures, not via this class directly. The
// BuildClassifierInputFromWindow() method that used to exist here has been
// removed -- nothing should call it anymore.
//
// Attach nothing — this is plain data, owned one-per-station by FactoryManager.
// -----------------------------------------------------------------------------

using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class StationAccumulator
{
    public const int WindowSeconds = 30;

    // Training-data min/max per continuous feature, used to clamp the 30s
    // window average BEFORE it's fed to any model -- keeps inputs inside the
    // distribution the model actually learned, instead of extrapolating.
    // Simulated sensors drift independently/randomly, so without this an
    // average can land on combinations (e.g. high experience + high fatigue
    // + low output, all at once) that never co-occur in real training data,
    // producing nonsense predictions like 18.9% or 127.7% efficiency.
    private static readonly Dictionary<string, (float min, float max)> TrainingRange =
        new Dictionary<string, (float, float)>
    {
        {"age",              (18f, 60f)},
        {"experience_years", (0.5f, 20f)},
        {"shift_duration",   (6f, 12f)},
        {"hours_worked",     (3f, 12f)},
        {"workload",         (1f, 5f)},
        {"fatigue_level",    (0f, 10f)},
        {"attention_level",  (0f, 10f)},
        {"stress_level",     (0f, 10f)},
        {"reaction_time",    (0.5f, 4f)},
        {"error_count",      (0f, 12f)},
        {"defect_count",     (0f, 9f)},
        {"comm_delay_sec",   (5f, 110f)},
        {"absenteeism",      (0f, 8f)},
        {"training_level",   (0.2f, 1f)},
        {"smv",              (0.25f, 0.9f)},
        {"avg_cycle_min",    (0.2f, 2.1f)},
        {"target_units_hr",  (18f, 70f)},
        {"capacity_per_hr",  (25f, 260f)},
    };

    private readonly Queue<Dictionary<string, float>> _window = new Queue<Dictionary<string, float>>();

    // True running totals since the station started (never reset, truly cumulative).
    public float CumulativeErrorCount { get; private set; }
    public float CumulativeDefectCount { get; private set; }
    public int SecondsRecorded { get; private set; }

    /// <summary>Call exactly once per second per station with that second's raw sensor snapshot.</summary>
    public void RecordSecond(SewingStationData station)
    {
        var snapshot = new Dictionary<string, float>();
        foreach (var def in SewingStationData.SensorDefinitions)
            snapshot[def.name] = station.Sensors[def.name].value;

        _window.Enqueue(snapshot);
        if (_window.Count > WindowSeconds) _window.Dequeue();

        // error_count/defect_count are now themselves running cumulative tallies
        // (SensorChannel.SensorDriftMode.CumulativeCount -- see SewingStationData),
        // so the latest snapshot value already IS the total so far. Track the
        // current value directly rather than summing it again every second,
        // which would have multiplied an already-cumulative count by the
        // number of seconds elapsed.
        CumulativeErrorCount = snapshot["error_count"];
        CumulativeDefectCount = snapshot["defect_count"];
        SecondsRecorded++;
    }

    public bool HasFullWindow => _window.Count >= WindowSeconds;
    public int SamplesInWindow => _window.Count;

    /// <summary>Average of every sensor over the current rolling window (up to 30 samples), clamped to the training data's observed range so the model never extrapolates wildly.</summary>
    public Dictionary<string, float> GetWindowAverages()
    {
        var sums = new Dictionary<string, float>();
        foreach (var def in SewingStationData.SensorDefinitions) sums[def.name] = 0f;

        foreach (var snap in _window)
            foreach (var kv in snap)
                sums[kv.Key] += kv.Value;

        int n = _window.Count == 0 ? 1 : _window.Count;
        var avgs = new Dictionary<string, float>();
        foreach (var kv in sums)
        {
            float v = kv.Value / n;
            if (TrainingRange.TryGetValue(kv.Key, out var range))
                v = Mathf.Clamp(v, range.min, range.max);
            avgs[kv.Key] = v;
        }
        return avgs;
    }

    /// <summary>22 features for efficiency_regressor.onnx, built from the 30s window average.</summary>
    public float[] BuildRegressorInputFromWindow(WorkerModelInference modelRunner, SewingStationData station)
    {
        var avg = GetWindowAverages();
        return modelRunner.BuildEfficiencyInput(
            age: avg["age"], experienceYears: avg["experience_years"],
            shiftDurationHr: avg["shift_duration"], hoursWorked: avg["hours_worked"],
            fatigueLevel: avg["fatigue_level"], smv: avg["smv"], avgCycleMin: avg["avg_cycle_min"],
            targetUnitsHr: avg["target_units_hr"], capacityPerHr: avg["capacity_per_hr"],
            errorCount: avg["error_count"], defectCount: avg["defect_count"],
            absenteeismDays: avg["absenteeism"],
            experienceTier: station.experienceTier, machineType: station.machineType);
    }
}
