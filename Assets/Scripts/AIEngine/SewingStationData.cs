// SewingStationData.cs
// -----------------------------------------------------------------------------
// One sewing-machine station's full set of sensors. Each sensor is named after
// the corresponding model feature (age, fatigue_level, smv, etc.) and either
// auto-drifts over time (simulating a live sensor feed) or holds whatever
// value the dashboard slider last set, when auto-simulation is switched off.
//
// This is plain data (not a MonoBehaviour) so FactoryManager can own a simple
// List<SewingStationData> without needing one GameObject per station.
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using UnityEngine;

public enum SensorDriftMode
{
    Live,            // genuinely moment-to-moment, random-walks within range (old default behavior)
    Static,          // stable attribute -- never changes on its own (age, experience_years, ...)
    Monotonic,       // only counts upward over time (hours_worked)
    CumulativeCount, // only counts upward, in sporadic small steps (error_count, defect_count)
}

[Serializable]
public class SensorChannel
{
    public string featureName;
    public float value;
    public float min;
    public float max;

    // When true, Tick() makes the value wander on its own (simulated sensor feed).
    // When false, the value only changes when something else (the dashboard slider) sets it.
    public bool autoSimulate = true;

    // How fast the value can drift, as a fraction of its (max-min) range per second.
    // Only used when driftMode == Live.
    public float driftFraction = 0.10f;

    // Not every "feature" is a live sensor reading. age/experience/training etc.
    // are stable per-worker attributes that shouldn't randomly wander every
    // second; hours_worked should only count up; error/defect counts are
    // cumulative tallies that shouldn't randomly decrease. Defaults to Live
    // (the old behavior) and SewingStationData.Create() assigns the correct
    // mode per feature.
    public SensorDriftMode driftMode = SensorDriftMode.Live;

    // Used only when driftMode == Monotonic (e.g. hours_worked counting up
    // over the shift).
    public float monotonicRatePerSecond = 0f;

    public void Init(string name, float minV, float maxV, float startValue)
    {
        featureName = name;
        min = minV;
        max = maxV;
        value = Mathf.Clamp(startValue, minV, maxV);
    }

    public void Tick(float deltaTime)
    {
        if (!autoSimulate) return;

        switch (driftMode)
        {
            case SensorDriftMode.Static:
                // Identity/configuration attribute (age, experience_years,
                // shift_duration, training_level, smv, ...) -- doesn't change
                // on its own, short-term or otherwise.
                return;

            case SensorDriftMode.Monotonic:
                // Counts up only (hours_worked rising over the shift), never
                // wanders back down.
                value = Mathf.Clamp(value + monotonicRatePerSecond * deltaTime, min, max);
                return;

            case SensorDriftMode.CumulativeCount:
                // error_count / defect_count: a running tally of events that
                // have already happened can't un-happen, so it only ticks up,
                // in small sporadic increments rather than every frame.
                if (UnityEngine.Random.value < deltaTime * 0.05f)
                {
                    value = Mathf.Min(value + 1f, max);
                }
                return;

            default: // Live -- genuinely moment-to-moment physiological/operational signal
                float range = max - min;
                float step = range * driftFraction * deltaTime;
                value = Mathf.Clamp(value + UnityEngine.Random.Range(-step, step), min, max);
                return;
        }
    }
}

public class SewingStationData
{
    public string stationName;
    public string machineType;     // fixed per station: one of "1ND","2OL","4OL","2CSL","BT","IR"
    public string experienceTier;  // fixed per station: one of "New","Developing","Skilled","Expert"

    public Dictionary<string, SensorChannel> Sensors = new Dictionary<string, SensorChannel>();

    // Latest model outputs, refreshed periodically by FactoryManager.
    // Units produced since simulation started, incremented once per avg_cycle_min interval.
    // Treated as seconds for demo speed (2.5 avg_cycle_min = 1 unit every 2.5 real seconds).
    public int   TotalFinished       { get; private set; } = 0;
    private float _cycleAccumulator  = 0f;

    // public int TotalFinished { get; private set; } = 0;
    // private float _cycleAccumulator = 0f;

    public float LastBottleneckProbability;
    public float LastPredictedEfficiency;

    // The 18 continuous sensors shared between both models, with realistic
    // min/max ranges pulled from the original training data.
    public static readonly (string name, float min, float max)[] SensorDefinitions = new (string, float, float)[]
    {
        ("age",              18f,  60f),
        ("experience_years", 0.5f, 20f),
        ("shift_duration",   6f,   12f),
        ("hours_worked",     3f,   12f), // aligned with StationAccumulator.TrainingRange (model's trained range)
        ("workload",         1f,   5f),
        ("fatigue_level",    0f,   10f),
        ("attention_level",  0f,   10f),
        ("stress_level",     0f,   10f),
        ("reaction_time",    0.5f, 4f),
        ("error_count",      0f,   12f),
        ("defect_count",     0f,   9f),
        ("comm_delay_sec",   5f,   110f),
        ("absenteeism",      0f,   8f),
        ("training_level",   0.2f, 1f),
        ("smv",              0.25f,0.9f),
        ("avg_cycle_min",    0.2f, 2.1f),
        ("target_units_hr",  18f,  70f),
        ("capacity_per_hr",  25f,  260f),
    };

    public static SewingStationData Create(string name, string machineType, string experienceTier, System.Random rng)
    {
        var s = new SewingStationData
        {
            stationName = name,
            machineType = machineType,
            experienceTier = experienceTier,
        };

        foreach (var def in SensorDefinitions)
        {
            float start = def.min + (float)rng.NextDouble() * (def.max - def.min);
            var c = new SensorChannel();
            c.Init(def.name, def.min, def.max, start);
            ApplyDriftMode(c, def.name);
            s.Sensors[def.name] = c;
        }

        // hours_worked can't sensibly exceed today's shift length, and should
        // count UP from wherever it starts rather than drift randomly.
        var shiftChannel = s.Sensors["shift_duration"];
        var hoursChannel = s.Sensors["hours_worked"];
        hoursChannel.value = Mathf.Min(hoursChannel.value, shiftChannel.value);
        // ~1 simulated hour per 50 real seconds -- visibly progresses during a
        // short demo session without dominating it.
        hoursChannel.monotonicRatePerSecond = 0.02f;

        return s;
    }

public void Tick(float deltaTime)
    {
        foreach (var c in Sensors.Values)
            c.Tick(deltaTime);

        // Increment TotalFinished once per avg_cycle_min interval.
        // avg_cycle_min is in minutes but treated as seconds for demo speed.
        if (Sensors.TryGetValue("avg_cycle_min", out var cycCh) && cycCh.value > 0f)
        {
            _cycleAccumulator += deltaTime;
            if (_cycleAccumulator >= cycCh.value)
            {
                TotalFinished++;
                _cycleAccumulator -= cycCh.value;
            }
        }
    }

    // NOTE: BuildClassifierInput() (14 features for the old single-station
    // bottleneck_classifier.onnx) has been removed -- that model is retired.
    // Bottleneck detection now runs via bottleneck_dependency_model.onnx,
    // fed through MachineDependencyFeatures.cs, which needs the whole line's
    // data at once rather than one station's raw sensors.

    /// <summary>
    /// Most of the 18 features are live sensor/physiological readings that
    /// legitimately fluctuate second to second (workload, fatigue_level,
    /// attention_level, stress_level, reaction_time, comm_delay_sec) and keep
    /// the original random-walk behavior. The rest are stable per-worker or
    /// per-station attributes, or cumulative counters, and need a different
    /// drift mode so they behave realistically over a short demo session.
    /// </summary>
    private static void ApplyDriftMode(SensorChannel c, string featureName)
    {
        switch (featureName)
        {
            case "age":
            case "experience_years":
            case "shift_duration":
            case "training_level":
            case "absenteeism":
            case "smv":
            case "target_units_hr":
            case "capacity_per_hr":
                c.driftMode = SensorDriftMode.Static;
                break;

            case "hours_worked":
                c.driftMode = SensorDriftMode.Monotonic;
                break;

            case "error_count":
            case "defect_count":
                c.driftMode = SensorDriftMode.CumulativeCount;
                break;

            default:
                c.driftMode = SensorDriftMode.Live;
                break;
        }
    }

    /// <summary>22-feature input for efficiency_regressor.onnx, via the model runner's one-hot helper.</summary>
    public float[] BuildRegressorInput(WorkerModelInference modelRunner)
    {
        return modelRunner.BuildEfficiencyInput(
            age: Sensors["age"].value,
            experienceYears: Sensors["experience_years"].value,
            shiftDurationHr: Sensors["shift_duration"].value,
            hoursWorked: Sensors["hours_worked"].value,
            fatigueLevel: Sensors["fatigue_level"].value,
            smv: Sensors["smv"].value,
            avgCycleMin: Sensors["avg_cycle_min"].value,
            targetUnitsHr: Sensors["target_units_hr"].value,
            capacityPerHr: Sensors["capacity_per_hr"].value,
            errorCount: Sensors["error_count"].value,
            defectCount: Sensors["defect_count"].value,
            absenteeismDays: Sensors["absenteeism"].value,
            experienceTier: experienceTier,
            machineType: machineType
        );
    }
}
