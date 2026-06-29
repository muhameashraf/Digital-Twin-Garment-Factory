// AIInsightGenerator.cs
// -----------------------------------------------------------------------
// Generates a single human-readable "AI insight" sentence each prediction
// cycle, describing the root cause of the current bottleneck and what the
// supervisor should do about it. Uses data that FactoryManager already has
// (bottleneck probs, attribution, dependency features, efficiency) -- no
// extra inference runs needed.
//
// Example outputs:
//  "Station 3 drives 41% of factory bottleneck risk. Root cause: WIP
//   accumulation (↓ reduce) and fatigue level (↓ reduce). Recommend:
//   adjust feed rate from Station 2 and schedule a break."
//
//  "Factory is running normally. Station 4 has highest risk (22%) but all
//   stations are below the alert threshold."
//
// Designed as a static utility -- no MonoBehaviour needed.
// -----------------------------------------------------------------------

using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class AIInsightGenerator
{
    // Action verb lookup for each feature direction
    private static readonly Dictionary<string, string> ActionVerbs = new Dictionary<string, string>
    {
        { "↓ reduce", "reduce" },
        { "↑ raise",  "increase" },
    };

    // Friendly operational action suggestions per feature
    private static readonly Dictionary<string, string> OperationalFix = new Dictionary<string, string>
    {
        { "WIP accumulation",    "reduce incoming batch size or increase downstream throughput" },
        { "WIP pressure ↑",      "slow the upstream feed rate" },
        { "Fatigue level",       "schedule a short worker break" },
        { "Error count",         "run a quality check and review operator technique" },
        { "Defect count",        "inspect machine calibration and raw material quality" },
        { "Avg cycle (min)",     "review operation method and identify motion waste" },
        { "Capacity/hr",         "reassign an additional worker or increase machine speed" },
        { "Efficiency %",        "review workload balance and operator skill assignment" },
        { "Hours worked",        "consider shift rotation to reduce cumulative fatigue" },
        { "Upstream capacity",   "strengthen upstream station throughput" },
        { "Downstream cap.",     "strengthen downstream station to pull more output" },
        { "Capacity ratio ↑",    "balance inflow from upstream to match this station's pace" },
        { "Capacity ratio ↓",    "increase this station's output to match downstream demand" },
        { "Upstream effic.",     "investigate upstream worker performance or machine faults" },
        { "Inflow rate",         "modulate the upstream station's production rate" },
    };

    /// <summary>
    /// Generate one insight sentence for the current prediction cycle.
    /// </summary>
    /// <param name="bottleneckProbs">Per-station bottleneck probabilities.</param>
    /// <param name="primaryIdx">Index of the station with the highest probability.</param>
    /// <param name="stationNames">Names of the stations.</param>
    /// <param name="predictedEfficiencies">Per-station efficiency predictions.</param>
    /// <param name="attributions">Top contributing features for the primary station (may be null).</param>
    /// <param name="depFeatures">Full line dependency features (may be null).</param>
    /// <param name="bottleneckThreshold">Threshold above which a station is considered at risk.</param>
    public static string Generate(
        float[] bottleneckProbs,
        int primaryIdx,
        string[] stationNames,
        float[] predictedEfficiencies,
        List<BottleneckAttribution.FeatureImpact> attributions,
        List<MachineDependencyFeatures> depFeatures,
        float bottleneckThreshold = 0.5f)
    {
        if (bottleneckProbs == null || bottleneckProbs.Length == 0)
            return "⊙ AI insight: warming up — collecting sensor data...";

        float primaryProb = primaryIdx >= 0 && primaryIdx < bottleneckProbs.Length
            ? bottleneckProbs[primaryIdx] : 0f;
        string primaryName = primaryIdx >= 0 && primaryIdx < stationNames.Length
            ? stationNames[primaryIdx] : "Unknown";

        // ---- scenario: factory running normally ----------------------
        if (primaryProb < bottleneckThreshold)
        {
            return $"⊙ All stations nominal. {primaryName} has highest risk " +
                   $"({primaryProb:P0}) — below alert threshold. Monitor fatigue and WIP.";
        }

        // ---- bottleneck detected: build detailed insight -------------
        // 1. Share of total risk
        float probSum = 0f;
        foreach (var p in bottleneckProbs) probSum += p;
        float share = probSum > 0.001f ? primaryProb / probSum * 100f : 0f;

        // 2. Efficiency of primary station
        float eff = primaryIdx >= 0 && primaryIdx < predictedEfficiencies.Length
            ? predictedEfficiencies[primaryIdx] : 0f;

        // 3. Build root-cause clause from attribution
        var sb = new StringBuilder();
        sb.Append($"⊙ {primaryName} drives {share:F0}% of factory bottleneck risk " +
                  $"(P={primaryProb:P0}, efficiency={eff:F1}%). ");

        if (attributions != null && attributions.Count > 0)
        {
            sb.Append("Root cause: ");
            for (int i = 0; i < Mathf.Min(attributions.Count, 3); i++)
            {
                var imp = attributions[i];
                sb.Append($"{imp.featureName} ({imp.direction}, now {imp.currentValue:F1})");
                if (i < attributions.Count - 1 && i < 2) sb.Append("; ");
            }
            sb.Append(". ");

            // 4. Recommend action from top factor
            var topImpact = attributions[0];
            if (OperationalFix.TryGetValue(topImpact.featureName, out string fix))
                sb.Append($"Recommend: {fix}.");
            else
            {
                string verb;
                if (!ActionVerbs.TryGetValue(topImpact.direction, out verb)) verb = "address";
                sb.Append($"Recommend: {verb} {topImpact.featureName}.");
            }
        }
        else
        {
            sb.Append("Attribution data not yet available — window still filling.");
        }

        // 5. Downstream impact sentence (if a downstream station is visible)
        if (depFeatures != null && primaryIdx + 1 < depFeatures.Count)
        {
            var ds = depFeatures[primaryIdx + 1];
            float wipPressure = ds.wip_pressure_from_up;
            string nextName = primaryIdx + 1 < stationNames.Length ? stationNames[primaryIdx + 1] : $"Station {primaryIdx + 2}";
            if (wipPressure > 5f)
                sb.Append($" This creates {wipPressure:F0} units/hr WIP pressure on {nextName}.");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Generates a shorter one-liner suitable for the station popup title area.
    /// </summary>
    public static string GenerateForStation(
        int stationIdx,
        float bottleneckProb,
        float efficiency,
        List<BottleneckAttribution.FeatureImpact> attributions)
    {
        if (bottleneckProb < 0.25f)
            return $"Running normally — efficiency {efficiency:F1}%.";

        string riskWord = bottleneckProb > 0.65f ? "HIGH" : "ELEVATED";
        string topFactor = attributions != null && attributions.Count > 0
            ? attributions[0].featureName : "unknown factor";

        return $"{riskWord} bottleneck risk ({bottleneckProb:P0}). " +
               $"Primary driver: {topFactor}. Efficiency: {efficiency:F1}%.";
    }

    /// <summary>
    /// Returns a full multi-line report for a given station's popup window.
    /// </summary>
    public static string GenerateDetailedReport(
        string stationName,
        float bottleneckProb,
        float efficiency,
        string anomalyClass,
        List<BottleneckAttribution.FeatureImpact> attributions,
        MachineDependencyFeatures depFeat,
        float bottleneckThreshold = 0.5f)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"STATION ANALYSIS: {stationName}");
        sb.AppendLine($"Bottleneck risk:  {bottleneckProb:P0}  |  Efficiency: {efficiency:F1}%");
        sb.AppendLine($"Worker status:    {anomalyClass}");
        sb.AppendLine($"WIP accumulation: {depFeat.wip_accum_rate:F1} units/hr");
        sb.AppendLine($"Upstream pressure:{depFeat.wip_pressure_from_up:F1} units/hr");
        sb.AppendLine();

        if (attributions != null && attributions.Count > 0)
        {
            sb.AppendLine("TOP CONTRIBUTING FACTORS:");
            for (int i = 0; i < attributions.Count; i++)
            {
                var imp = attributions[i];
                sb.AppendLine($"  {i + 1}. {imp.featureName}: current={imp.currentValue:F1}  " +
                              $"action={imp.direction}  impact=-{imp.probabilityDrop:P0}");
                if (OperationalFix.TryGetValue(imp.featureName, out string fix))
                    sb.AppendLine($"     → {fix}");
            }
        }

        return sb.ToString();
    }
}
