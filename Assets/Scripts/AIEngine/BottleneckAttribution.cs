// BottleneckAttribution.cs
// -----------------------------------------------------------------------
// For each station, computes how much each of the 17 dependency-model
// features is "contributing" to that station's bottleneck probability,
// via a lightweight perturbation sensitivity analysis:
//   - For each feature f, clamp it to its "best" realistic value
//     (low fatigue, high capacity, low WIP pressure, etc.)
//   - Re-run the model and measure how much the probability drops
//   - The drop IS the feature's contribution for this cycle
//
// This is honest and transparent -- it tells the supervisor exactly
// which real operational lever to pull to reduce the bottleneck risk.
// -----------------------------------------------------------------------

using System.Collections.Generic;
using UnityEngine;

public static class BottleneckAttribution
{
    // Human-readable names for the 17 features in exact model order
    public static readonly string[] FeatureNames =
    {
        "Capacity/hr",        // 0  capacity_per_hr
        "Efficiency %",       // 1  efficiency_pct
        "Avg cycle (min)",    // 2  avg_cycle_min
        "SMV",                // 3  smv
        "Fatigue level",      // 4  fatigue_level
        "Error count",        // 5  error_count
        "Defect count",       // 6  defect_count
        "Hours worked",       // 7  hours_worked
        "Line position",      // 8  seq
        "WIP accumulation",   // 9  wip_accum_rate
        "Inflow rate",        // 10 inflow_rate
        "Upstream capacity",  // 11 upstream_capacity
        "Downstream cap.",    // 12 downstream_capacity
        "Capacity ratio ↑",   // 13 capacity_ratio_up
        "Capacity ratio ↓",   // 14 capacity_ratio_dn
        "WIP pressure ↑",     // 15 wip_pressure_from_up
        "Upstream effic.",    // 16 upstream_efficiency
    };

    // "Best" value for each feature -- what we clamp to when measuring
    // how much probability drops if this feature were at its best.
    // High capacity, high efficiency, low fatigue/errors/WIP = better.
    // For line-position (seq) and ratios we use neutral values.
    private static readonly float[] BestValues =
    {
        200f,  // capacity_per_hr    -- high capacity = less bottleneck
        100f,  // efficiency_pct     -- full efficiency
        0.4f,  // avg_cycle_min      -- fast cycle
        0.3f,  // smv                -- low standard minute value
        1.0f,  // fatigue_level      -- minimal fatigue
        0f,    // error_count        -- no errors
        0f,    // defect_count       -- no defects
        3f,    // hours_worked       -- early in shift (fresh)
        3f,    // seq                -- neutral midline position
        0f,    // wip_accum_rate     -- no WIP accumulation
        200f,  // inflow_rate        -- high inflow
        200f,  // upstream_capacity  -- strong upstream
        200f,  // downstream_capacity-- strong downstream
        1.0f,  // capacity_ratio_up  -- balanced with upstream
        1.0f,  // capacity_ratio_dn  -- balanced with downstream
        0f,    // wip_pressure_from_up -- no upstream pressure
        100f,  // upstream_efficiency -- perfect upstream efficiency
    };

    public struct FeatureImpact
    {
        public int featureIndex;
        public string featureName;
        public float currentValue;
        public float probabilityDrop; // how much P(bottleneck) falls if this feature were at its best
        public string direction;      // "↑ raise" or "↓ reduce" = what to do
    }

    /// <summary>
    /// Returns the top N features contributing to stationIdx's bottleneck probability,
    /// sorted by impact descending. Runs the model N_features+1 extra times (cheap, CPU).
    /// </summary>
    public static List<FeatureImpact> GetTopContributors(
        WorkerModelInference modelRunner,
        List<MachineDependencyFeatures> line,
        int stationIdx,
        float baseProbability,
        int topN = 3)
    {
        float[] baseRaw = line[stationIdx].ToFeatureArray();
        var impacts = new List<FeatureImpact>();

        for (int f = 0; f < FeatureNames.Length; f++)
        {
            float[] perturbed = (float[])baseRaw.Clone();
            perturbed[f] = BestValues[f];

            // standardize exactly as WorkerModelInference.BuildDependencyInput does
            float[] scaled = ScaleFeatures(perturbed);
            float newProb = modelRunner.PredictBottleneckDependencyProbability(scaled);
            float drop = baseProbability - newProb;

            if (drop > 0.001f) // only care about meaningful drops
            {
                impacts.Add(new FeatureImpact
                {
                    featureIndex = f,
                    featureName = FeatureNames[f],
                    currentValue = baseRaw[f],
                    probabilityDrop = drop,
                    direction = GetDirection(f),
                });
            }
        }

        impacts.Sort((a, b) => b.probabilityDrop.CompareTo(a.probabilityDrop));
        return impacts.Count > topN ? impacts.GetRange(0, topN) : impacts;
    }

    private static string GetDirection(int f)
    {
        // features where higher is worse (fatigue, errors, WIP, cycle time)
        int[] higherIsBad = { 2, 4, 5, 6, 7, 9, 15 };
        foreach (var i in higherIsBad) if (i == f) return "↓ reduce";
        // features where lower is worse (capacity, efficiency)
        return "↑ raise";
    }

    // mean/scale from WorkerModelInference -- duplicated here so attribution
    // can be computed without needing the private arrays from that class.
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
    private static float[] ScaleFeatures(float[] raw)
    {
        float[] s = new float[raw.Length];
        for (int i = 0; i < raw.Length; i++)
            s[i] = (raw[i] - DependencyMean[i]) / DependencyScale[i];
        return s;
    }
}
