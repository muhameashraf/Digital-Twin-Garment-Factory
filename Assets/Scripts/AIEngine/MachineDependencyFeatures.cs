// MachineDependencyFeatures.cs
// -----------------------------------------------------------------------------
// Computes the 6 line-dependency features that bottleneck_dependency_model.onnx
// needs on top of the per-station window averages StationAccumulator already
// produces: upstream/downstream capacity, capacity ratios, WIP pressure, and
// upstream efficiency. These were originally pre-computed offline into
// final_dataset_with_dependencies.csv; this class reproduces that same math
// LIVE, every cycle, from the 6 live SewingStationData stations + their
// StationAccumulator window averages, using "seq" = the station's index+1
// in FactoryManager's station list (i.e. its fixed position on the line).
//
// Formula source (reverse-engineered + verified against every row of
// final_dataset_with_dependencies.csv, 0 mismatches across 5454 rows):
//   inflow_rate[seq]      = capacity_per_hr[seq-1]              (seq==1: own capacity_per_hr)
//   wip_accum_rate[seq]   = max(0, inflow_rate[seq] - capacity_per_hr[seq])
//   upstream_capacity     = capacity_per_hr[seq-1]              (seq==1: own capacity_per_hr)
//   downstream_capacity   = capacity_per_hr[seq+1]              (last station: own capacity_per_hr)
//   capacity_ratio_up     = capacity_per_hr / (upstream_capacity + 1e-6)
//   capacity_ratio_dn     = capacity_per_hr / (downstream_capacity + 1e-6)
//   wip_pressure_from_up  = wip_accum_rate[seq-1]                (seq==1: 0)
//   upstream_efficiency   = efficiency_pct[seq-1]                (seq==1: own efficiency_pct)
//
// "efficiency_pct" here is each station's LIVE predicted efficiency from
// efficiency_regressor.onnx (StationAccumulator.BuildRegressorInputFromWindow
// -> WorkerModelInference.PredictEfficiency), since that's the closest live
// analogue to the training data's efficiency_pct column. "capacity_per_hr" is
// each station's window-averaged capacity_per_hr sensor value.
// -----------------------------------------------------------------------------

using System.Collections.Generic;
using UnityEngine;

/// <summary>One station's full set of inputs for bottleneck_dependency_model.onnx, for one cycle.</summary>
public struct MachineDependencyFeatures
{
    public int seq;
    public float capacity_per_hr;
    public float efficiency_pct;
    public float avg_cycle_min;
    public float smv;
    public float fatigue_level;
    public float error_count;
    public float defect_count;
    public float hours_worked;
    public float wip_accum_rate;
    public float inflow_rate;
    public float upstream_capacity;
    public float downstream_capacity;
    public float capacity_ratio_up;
    public float capacity_ratio_dn;
    public float wip_pressure_from_up;
    public float upstream_efficiency;

    /// <summary>17 floats in bottleneck_dependency_model.onnx's exact trained feature order.</summary>
    public float[] ToFeatureArray()
    {
        return new float[]
        {
            capacity_per_hr, efficiency_pct, avg_cycle_min, smv, fatigue_level,
            error_count, defect_count, hours_worked, seq,
            wip_accum_rate, inflow_rate,
            upstream_capacity, downstream_capacity,
            capacity_ratio_up, capacity_ratio_dn,
            wip_pressure_from_up, upstream_efficiency,
        };
    }

    /// <summary>
    /// Builds dependency features for every station on the line in one pass.
    /// Stations are assumed ordered seq = 1..N by their index in the lists
    /// (this matches FactoryManager's MachineTypes/ExperienceTiers cycling,
    /// which doesn't encode a line sequence on its own).
    /// windowAverages[i] = StationAccumulator[i].GetWindowAverages().
    /// predictedEfficiencies[i] = live efficiency_regressor.onnx output for station i.
    /// </summary>
    public static List<MachineDependencyFeatures> BuildForLine(
        List<Dictionary<string, float>> windowAverages,
        float[] predictedEfficiencies)
    {
        int n = windowAverages.Count;
        var capacity = new float[n];
        var wip = new float[n];
        var inflow = new float[n];

        // Pass 1: capacity per station, plus inflow/wip which only depend on upstream capacity.
        for (int i = 0; i < n; i++)
        {
            capacity[i] = windowAverages[i]["capacity_per_hr"];
        }
        for (int i = 0; i < n; i++)
        {
            inflow[i] = (i == 0) ? capacity[i] : capacity[i - 1];
            wip[i] = Mathf.Max(0f, inflow[i] - capacity[i]);
        }

        // Pass 2: assemble full feature set per station (needs wip[i-1] from pass 1).
        var result = new List<MachineDependencyFeatures>(n);
        for (int i = 0; i < n; i++)
        {
            var avg = windowAverages[i];
            float upCap = (i == 0) ? capacity[i] : capacity[i - 1];
            float dnCap = (i == n - 1) ? capacity[i] : capacity[i + 1];
            float upEff = (i == 0) ? predictedEfficiencies[i] : predictedEfficiencies[i - 1];
            float wipUp = (i == 0) ? 0f : wip[i - 1];

            result.Add(new MachineDependencyFeatures
            {
                seq = i + 1,
                capacity_per_hr = capacity[i],
                efficiency_pct = predictedEfficiencies[i],
                avg_cycle_min = avg["avg_cycle_min"],
                smv = avg["smv"],
                fatigue_level = avg["fatigue_level"],
                error_count = avg["error_count"],
                defect_count = avg["defect_count"],
                hours_worked = avg["hours_worked"],
                wip_accum_rate = wip[i],
                inflow_rate = inflow[i],
                upstream_capacity = upCap,
                downstream_capacity = dnCap,
                capacity_ratio_up = capacity[i] / (upCap + 1e-6f),
                capacity_ratio_dn = capacity[i] / (dnCap + 1e-6f),
                wip_pressure_from_up = wipUp,
                upstream_efficiency = upEff,
            });
        }
        return result;
    }
}
