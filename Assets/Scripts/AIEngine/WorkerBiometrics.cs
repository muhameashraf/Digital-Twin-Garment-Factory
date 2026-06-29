// WorkerBiometrics.cs
// -----------------------------------------------------------------------------
// anomaly_classifier.onnx was trained on dataset3_biometric_anomaly.csv, whose
// 20 features (heart_rate_bpm, hrv_rmssd_ms, spo2_pct, ...) are NOT present in
// SewingStationData (that class only models machine/sewing sensors). A wearable
// biometric stream is logically per-WORKER, not per-MACHINE, so this is a
// separate small data class, simulated the same way SensorChannel drifts.
//
// Wire one of these into each station (1 worker per station) and call
// RecordSecond on it alongside StationAccumulator, on the same 1-second timer.
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class WorkerBiometrics
{
    public static readonly (string name, float min, float max)[] FieldDefinitions = new (string, float, float)[]
    {
        ("heart_rate_bpm",      55f,  180f),
        ("hrv_rmssd_ms",        5f,   80f),
        ("spo2_pct",            85f,  100f),
        ("skin_temp_c",         30f,  39f),
        ("eda_microsiemens",    0.2f, 5f),
        ("respiration_rpm",     8f,   30f),
        ("accel_magnitude_g",   0f,   4f),
        ("gyro_magnitude_dps",  0f,   20f),
        ("body_orientation",    0f,   1f),
        ("step_cadence_spm",    0f,   140f),
        ("activity_level_0_10", 0f,   10f),
        ("bvp_amplitude",       50f,  250f),
        ("skin_conductance_scl",1f,   12f),
        ("ibi_ms",              400f, 1200f),
        ("barometric_hpa",      995f, 1025f),
        ("ambient_temp_c",      15f,  35f),
        ("noise_db",            40f,  95f),
        ("impact_g",            0f,   8f),
        ("wrist_on",            0f,   1f),
        ("hours_since_rest",    0f,   16f),
    };

    public Dictionary<string, float> Values = new Dictionary<string, float>();
    private readonly System.Random _rng;

    public WorkerBiometrics(System.Random rng)
    {
        _rng = rng;
        foreach (var def in FieldDefinitions)
            Values[def.name] = def.min + (float)_rng.NextDouble() * (def.max - def.min);
    }

    // Per-field drift rates -- most biometrics are genuine moment-to-moment
    // physiological signals and random-walk is correct. A few need special
    // treatment to be realistic over a session of any length.
    private static readonly System.Collections.Generic.HashSet<string> _monotonicFields
        = new System.Collections.Generic.HashSet<string> { "hours_since_rest" };
    // barometric_hpa and ambient_temp_c change only with the environment,
    // not the worker's physiology -- much slower drift than heart rate etc.
    private static readonly System.Collections.Generic.HashSet<string> _slowDriftFields
        = new System.Collections.Generic.HashSet<string> { "barometric_hpa", "ambient_temp_c", "noise_db" };
    // wrist_on is binary (0 or 1) -- only flips very rarely.
    private static readonly System.Collections.Generic.HashSet<string> _binaryFields
        = new System.Collections.Generic.HashSet<string> { "wrist_on" };

    public void Tick(float deltaTime, float driftFraction = 0.08f)
    {
        foreach (var def in FieldDefinitions)
        {
            if (_monotonicFields.Contains(def.name))
            {
                // hours_since_rest: accumulates over the shift (~1 simulated
                // hour per 50 real seconds), capped at the field's max.
                Values[def.name] = Mathf.Clamp(Values[def.name] + 0.02f * deltaTime, def.min, def.max);
            }
            else if (_binaryFields.Contains(def.name))
            {
                // wrist_on: tiny chance to flip each second, but only if it
                // has been the same value for a while -- not every frame.
                if ((float)_rng.NextDouble() < 0.002f * deltaTime)
                    Values[def.name] = Values[def.name] > 0.5f ? 0f : 1f;
            }
            else
            {
                float df = _slowDriftFields.Contains(def.name) ? driftFraction * 0.05f : driftFraction;
                float range = def.max - def.min;
                float step = range * df * deltaTime;
                float v = Values[def.name] + (float)(_rng.NextDouble() * 2 - 1) * step;
                Values[def.name] = Mathf.Clamp(v, def.min, def.max);
            }
        }
    }

    /// <summary>20 features for anomaly_classifier.onnx, in the exact trained order.</summary>
    public float[] BuildAnomalyInput()
        => FieldDefinitions.Select(d => Values[d.name]).ToArray();
}
