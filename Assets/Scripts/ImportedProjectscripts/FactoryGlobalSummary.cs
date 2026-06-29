// FactoryGlobalSummary.cs
// -----------------------------------------------------------------------
// Builds and maintains the GLOBAL SUMMARY PANEL shown at the TOP of the
// dashboard canvas (above all station cards). Shows:
//   - Factory-wide efficiency (average of all 6 predicted efficiencies)
//   - Primary bottleneck station name + its probability
//   - Overall factory risk level (LOW / MEDIUM / HIGH / CRITICAL)
//   - Total bottleneck score (sum of all station bottleneck probs / N)
//   - AI-generated insight line (forwarded from AIInsightGenerator)
//
// FactoryManager creates one instance of this after BuildDashboard() and
// calls Refresh() every prediction cycle (same frequency as station cards).
//
// This is intentionally self-contained -- it owns its own UI tree and
// does not depend on FactoryManager's internal StationUI list.
// -----------------------------------------------------------------------

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class FactoryGlobalSummary : MonoBehaviour
{
    // ── public refs (set by FactoryManager after Build()) ──────────────
    public Text factoryEfficiencyText;
    public Image factoryEfficiencyFill;
    public Text bottleneckStationText;
    public Text riskLevelText;
    public Image riskLevelBg;
    public Text avgBottleneckScoreText;
    public Text insightText;

    // Dependency arrows -- one row per station pair
    private readonly List<DependencyRow> _depRows = new List<DependencyRow>();

    private struct DependencyRow
    {
        public Text fromLabel;
        public Text toLabel;
        public Text pctLabel;
        public Image impactBar;
    }

    // ── colours ────────────────────────────────────────────────────────
    static readonly Color ColLow      = new Color(0.20f, 0.68f, 0.32f);
    static readonly Color ColMedium   = new Color(0.88f, 0.68f, 0.10f);
    static readonly Color ColHigh     = new Color(0.88f, 0.38f, 0.10f);
    static readonly Color ColCritical = new Color(0.80f, 0.18f, 0.18f);

    // ── Refresh -- called by FactoryManager every prediction cycle ──────
    public void Refresh(
        float[] predictedEfficiencies,
        float[] bottleneckProbs,
        int primaryBottleneckIndex,
        string[] stationNames,
        string insightLine,
        List<MachineDependencyFeatures> depFeatures)
    {
        // --- factory efficiency (mean) ----------------------------------
        float sumEff = 0f;
        foreach (var e in predictedEfficiencies) sumEff += e;
        float avgEff = predictedEfficiencies.Length > 0 ? sumEff / predictedEfficiencies.Length : 0f;

        if (factoryEfficiencyFill != null)
        {
            float t = Mathf.InverseLerp(0f, 100f, avgEff);
            var rt = factoryEfficiencyFill.rectTransform;
            rt.anchorMax = new Vector2(Mathf.Clamp01(t), rt.anchorMax.y);
            factoryEfficiencyFill.color = Color.Lerp(ColCritical, ColLow, t);
        }
        if (factoryEfficiencyText != null)
            factoryEfficiencyText.text = $"Factory efficiency: {avgEff:F1}%";

        // --- average bottleneck score -----------------------------------
        float sumBN = 0f;
        foreach (var p in bottleneckProbs) sumBN += p;
        float avgBN = bottleneckProbs.Length > 0 ? sumBN / bottleneckProbs.Length : 0f;
        if (avgBottleneckScoreText != null)
            avgBottleneckScoreText.text = $"Avg bottleneck score: {avgBN:P0}";

        // --- primary bottleneck station ---------------------------------
        string primaryName = (primaryBottleneckIndex >= 0 && primaryBottleneckIndex < stationNames.Length)
            ? stationNames[primaryBottleneckIndex] : "—";
        float primaryProb = (primaryBottleneckIndex >= 0 && primaryBottleneckIndex < bottleneckProbs.Length)
            ? bottleneckProbs[primaryBottleneckIndex] : 0f;
        if (bottleneckStationText != null)
            bottleneckStationText.text = $"Primary bottleneck: {primaryName}  ({primaryProb:P0})";

        // --- risk level -------------------------------------------------
        string riskLabel;
        Color riskColor;
        if (avgBN < 0.25f)      { riskLabel = "LOW";      riskColor = ColLow;      }
        else if (avgBN < 0.45f) { riskLabel = "MEDIUM";   riskColor = ColMedium;   }
        else if (avgBN < 0.65f) { riskLabel = "HIGH";     riskColor = ColHigh;     }
        else                    { riskLabel = "CRITICAL";  riskColor = ColCritical; }

        if (riskLevelText != null) riskLevelText.text = $"Factory risk: {riskLabel}";
        if (riskLevelBg   != null) riskLevelBg.color = riskColor;

        // --- AI insight -------------------------------------------------
        if (insightText != null) insightText.text = insightLine;

        // --- dependency arrows ------------------------------------------
        RefreshDependencyRows(bottleneckProbs, stationNames, depFeatures);
    }

    private void RefreshDependencyRows(
        float[] bottleneckProbs,
        string[] stationNames,
        List<MachineDependencyFeatures> depFeatures)
    {
        if (depFeatures == null || _depRows.Count == 0) return;

        // Show each station → downstream station pair with impact %
        for (int r = 0; r < _depRows.Count; r++)
        {
            var row = _depRows[r];
            int i = r; // upstream index
            int j = i + 1; // downstream index

            if (j >= depFeatures.Count) { HideRow(row); continue; }

            var feat = depFeatures[j]; // downstream station's dependency features

            // Impact = how much the downstream station's WIP is driven by upstream
            // We represent this as the WIP pressure from upstream normalised to [0,1]
            float wipPressureNorm = Mathf.Clamp01(feat.wip_pressure_from_up / 50f);
            float capacityRatioEffect = Mathf.Clamp01(1f - feat.capacity_ratio_up); // >1 = upstream faster
            float impactPct = Mathf.Clamp01((wipPressureNorm + capacityRatioEffect) * 0.5f) * 100f;

            string fromName = i < stationNames.Length ? stationNames[i] : $"S{i + 1}";
            string toName   = j < stationNames.Length ? stationNames[j] : $"S{j + 1}";

            if (row.fromLabel  != null) row.fromLabel.text  = fromName;
            if (row.toLabel    != null) row.toLabel.text    = $"→ {toName}";
            if (row.pctLabel   != null) row.pctLabel.text   = $"{impactPct:F0}%";
            if (row.impactBar  != null)
            {
                var rt = row.impactBar.rectTransform;
                rt.anchorMax = new Vector2(Mathf.Clamp01(impactPct / 100f), rt.anchorMax.y);
                row.impactBar.color = Color.Lerp(ColLow, ColCritical, impactPct / 100f);
            }
        }
    }

    private void HideRow(DependencyRow row)
    {
        if (row.fromLabel != null) row.fromLabel.text = "";
        if (row.toLabel   != null) row.toLabel.text = "";
        if (row.pctLabel  != null) row.pctLabel.text = "";
    }

    // ── Build -- called once by FactoryManager after its own BuildDashboard() ──
    /// <summary>Inserts the global summary panel as the FIRST child of contentParent,
    /// i.e. it appears above all per-station cards in the dashboard scroll.</summary>
    public static FactoryGlobalSummary Build(Transform contentParent, int stationCount)
    {
        // Panel root
        GameObject panelGO = NewUIObj("GlobalSummaryPanel", contentParent);
        panelGO.transform.SetAsFirstSibling();
        panelGO.AddComponent<Image>().color = new Color(0.10f, 0.10f, 0.13f, 1f);
        var layout = panelGO.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(14, 14, 12, 12);
        layout.spacing = 8;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        panelGO.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Add outline
        var outline = panelGO.AddComponent<Outline>();
        outline.effectColor = new Color(0.25f, 0.50f, 0.80f, 0.6f);
        outline.effectDistance = new Vector2(1, -1);

        var gs = panelGO.AddComponent<FactoryGlobalSummary>();

        // ─── Header ────────────────────────────────────────────────────
        var header = AddText(panelGO.transform, "◉  FACTORY OVERVIEW", 16, FontStyle.Bold);
        header.color = new Color(0.50f, 0.80f, 1.00f);
        header.GetComponent<LayoutElement>().minHeight = 28;

        // ─── KPI row (efficiency bar) ──────────────────────────────────
        var effLabel = AddText(panelGO.transform, "Factory efficiency: --", 13, FontStyle.Normal);
        effLabel.GetComponent<LayoutElement>().minHeight = 18;
        gs.factoryEfficiencyText = effLabel;

        (gs.factoryEfficiencyFill, _) = MakeGaugeBar(panelGO.transform, 22);

        // ─── Two-column KPI row ────────────────────────────────────────
        var kpiRow = NewUIObj("KpiRow", panelGO.transform);
        var kpiLayout = kpiRow.AddComponent<HorizontalLayoutGroup>();
        kpiLayout.spacing = 12;
        kpiLayout.childForceExpandWidth = true;
        kpiLayout.childForceExpandHeight = false;
        kpiRow.AddComponent<LayoutElement>().minHeight = 36;

        // Bottleneck station badge
        GameObject bnBadge = NewUIObj("BnBadge", kpiRow.transform);
        bnBadge.AddComponent<Image>().color = new Color(0.18f, 0.18f, 0.22f);
        var bnBadgeLayout = bnBadge.AddComponent<HorizontalLayoutGroup>();
        bnBadgeLayout.padding = new RectOffset(8, 8, 6, 6);
        bnBadgeLayout.childForceExpandWidth = false;
        bnBadge.AddComponent<LayoutElement>().flexibleWidth = 1f;
        var bnText = AddText(bnBadge.transform, "Primary bottleneck: --", 12, FontStyle.Bold);
        bnText.color = new Color(1f, 0.70f, 0.20f);
        bnText.horizontalOverflow = HorizontalWrapMode.Wrap;
        gs.bottleneckStationText = bnText;

        // Risk level badge
        GameObject riskBadge = NewUIObj("RiskBadge", kpiRow.transform);
        gs.riskLevelBg = riskBadge.AddComponent<Image>();
        gs.riskLevelBg.color = new Color(0.25f, 0.68f, 0.32f);
        var riskBadgeLayout = riskBadge.AddComponent<HorizontalLayoutGroup>();
        riskBadgeLayout.padding = new RectOffset(8, 8, 6, 6);
        riskBadge.AddComponent<LayoutElement>().minWidth = 140;
        var riskText = AddText(riskBadge.transform, "Factory risk: --", 12, FontStyle.Bold);
        riskText.color = Color.white;
        gs.riskLevelText = riskText;

        // ─── Avg score ────────────────────────────────────────────────
        var avgText = AddText(panelGO.transform, "Avg bottleneck score: --", 12, FontStyle.Normal);
        avgText.color = new Color(0.7f, 0.7f, 0.75f);
        avgText.GetComponent<LayoutElement>().minHeight = 18;
        gs.avgBottleneckScoreText = avgText;

        // ─── Dependency chain section ──────────────────────────────────
        var depHeader = AddText(panelGO.transform, "Station dependency chain:", 12, FontStyle.Bold);
        depHeader.color = new Color(0.7f, 0.85f, 1.0f);
        depHeader.GetComponent<LayoutElement>().minHeight = 20;

        for (int i = 0; i < stationCount - 1; i++)
        {
            var depRow = NewUIObj($"DepRow_{i}", panelGO.transform);
            var depRowLayout = depRow.AddComponent<HorizontalLayoutGroup>();
            depRowLayout.spacing = 6;
            depRowLayout.childForceExpandWidth = false;
            depRowLayout.childForceExpandHeight = false;
            depRow.AddComponent<LayoutElement>().minHeight = 20;

            var fromLbl = AddText(depRow.transform, $"S{i + 1}", 11, FontStyle.Normal);
            fromLbl.GetComponent<LayoutElement>().minWidth = 70;
            fromLbl.color = new Color(0.8f, 0.8f, 0.85f);

            var toLbl = AddText(depRow.transform, $"→ S{i + 2}", 11, FontStyle.Normal);
            toLbl.GetComponent<LayoutElement>().minWidth = 70;
            toLbl.color = new Color(0.6f, 0.75f, 0.9f);

            // mini impact bar
            GameObject miniBarBg = NewUIObj("DepBarBg", depRow.transform);
            miniBarBg.AddComponent<Image>().color = new Color(0.20f, 0.20f, 0.24f);
            miniBarBg.AddComponent<LayoutElement>().minWidth = 120;
            miniBarBg.GetComponent<LayoutElement>().minHeight = 14;

            GameObject miniBarFill = NewUIObj("DepBarFill", miniBarBg.transform);
            var fillRT = miniBarFill.GetComponent<RectTransform>();
            fillRT.anchorMin = new Vector2(0, 0);
            fillRT.anchorMax = new Vector2(0.1f, 1f);
            fillRT.offsetMin = fillRT.offsetMax = Vector2.zero;
            var fillImg = miniBarFill.AddComponent<Image>();
            fillImg.color = new Color(0.30f, 0.70f, 0.35f);

            var pctLbl = AddText(depRow.transform, "0%", 11, FontStyle.Bold);
            pctLbl.GetComponent<LayoutElement>().minWidth = 34;
            pctLbl.color = Color.white;

            gs._depRows.Add(new DependencyRow
            {
                fromLabel = fromLbl,
                toLabel   = toLbl,
                impactBar = fillImg,
                pctLabel  = pctLbl,
            });
        }

        // ─── AI Insight ───────────────────────────────────────────────
        var insightLbl = AddText(panelGO.transform, "⊙ AI insight: warming up...", 11, FontStyle.Italic);
        insightLbl.color = new Color(0.70f, 0.85f, 0.70f);
        insightLbl.horizontalOverflow = HorizontalWrapMode.Wrap;
        insightLbl.GetComponent<LayoutElement>().minHeight = 32;
        gs.insightText = insightLbl;

        return gs;
    }

    // ── Shared UI helpers (self-contained, no dependency on FactoryManager) ──

    private static GameObject NewUIObj(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    private static Text AddText(Transform parent, string content, int size, FontStyle style)
    {
        var go = NewUIObj("Text", parent);
        go.AddComponent<LayoutElement>();
        var t = go.AddComponent<Text>();
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.fontStyle = style;
        t.color = Color.white;
        t.text = content;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

    private static (Image fill, Text label) MakeGaugeBar(Transform parent, int height = 26)
    {
        var barGO = NewUIObj("GaugeBar", parent);
        barGO.AddComponent<LayoutElement>().minHeight = height;
        barGO.AddComponent<Image>().color = new Color(0.20f, 0.20f, 0.24f);

        var fillGO = NewUIObj("Fill", barGO.transform);
        var fillRT = fillGO.GetComponent<RectTransform>();
        fillRT.anchorMin = new Vector2(0, 0);
        fillRT.anchorMax = new Vector2(0, 1);
        fillRT.offsetMin = fillRT.offsetMax = Vector2.zero;
        var fillImg = fillGO.AddComponent<Image>();
        fillImg.color = new Color(0.30f, 0.75f, 0.35f);

        var labelGO = NewUIObj("Label", barGO.transform);
        var lRT = labelGO.GetComponent<RectTransform>();
        lRT.anchorMin = Vector2.zero;
        lRT.anchorMax = Vector2.one;
        lRT.offsetMin = lRT.offsetMax = Vector2.zero;
        var label = labelGO.AddComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.fontSize = 12;
        label.color = Color.white;
        label.alignment = TextAnchor.MiddleCenter;
        label.text = "--";

        return (fillImg, label);
    }
}
