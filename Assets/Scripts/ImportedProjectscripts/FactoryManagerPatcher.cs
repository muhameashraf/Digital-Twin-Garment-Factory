// FactoryManagerPatcher.cs
// -----------------------------------------------------------------------
// Auto-setup helper. Does TWO things only:
//
//  1. Creates any missing scene GameObjects (BottleneckHistoryChart,
//     SentisLSTMInference) so you don't have to add them manually.
//
//  2. Logs a clear status report once per second so you can verify
//     FactoryManager's GlobalSummary and AI insight are live.
//
// NOTE: GlobalSummary is already built and refreshed entirely inside
// FactoryManager.cs — this script does NOT touch it. Prior versions
// created a duplicate panel (bug); that is fixed here.
//
// Attach to the GameManager GameObject (or any persistent object).
// -----------------------------------------------------------------------

using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class FactoryManagerPatcher : MonoBehaviour
{
    // ── Reflection cache (correct field names from FactoryManager.cs) ──
    private FactoryManager _fm;
    private System.Reflection.FieldInfo _fBNProbs;   // _lastBottleneckProbs
    private System.Reflection.FieldInfo _fEffProbs;  // _lastPredictedEfficiencies
    private System.Reflection.FieldInfo _fDepFeats;  // _lastDependencyFeatures
    private System.Reflection.FieldInfo _fWorstIdx;  // _currentBottleneckStationIndex
    private System.Reflection.FieldInfo _fStations;  // _stations
    private System.Reflection.FieldInfo _fRunner;    // modelRunner (public)

    private bool _sceneSetupDone;

    void Start()
    {
        _fm = FindAnyObjectByType<FactoryManager>();
        if (_fm == null) { Debug.LogWarning("[Patcher] No FactoryManager found."); enabled = false; return; }

        // Correct flags: NonPublic for private fields, Public for modelRunner
        var privFlags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var pubFlags  = System.Reflection.BindingFlags.Public    | System.Reflection.BindingFlags.Instance;
        var T = typeof(FactoryManager);

        // Correct field names (verified against FactoryManager.cs source):
        _fBNProbs  = T.GetField("_lastBottleneckProbs",          privFlags);
        _fEffProbs = T.GetField("_lastPredictedEfficiencies",    privFlags);
        _fDepFeats = T.GetField("_lastDependencyFeatures",       privFlags);
        _fWorstIdx = T.GetField("_currentBottleneckStationIndex",privFlags);
        _fStations = T.GetField("_stations",                     privFlags);
        _fRunner   = T.GetField("modelRunner",                   pubFlags);

        StartCoroutine(AutoSetupAndMonitor());
    }

    IEnumerator AutoSetupAndMonitor()
    {
        // Wait for FactoryManager.Start() to finish (one frame)
        yield return null;
        yield return null;

        // ── Step 1: Create missing scene GameObjects ────────────────────
        EnsureSceneObject<BottleneckHistoryChart>("BottleneckChart");
        EnsureLSTM();
        _sceneSetupDone = true;
        Debug.Log("[Patcher] Scene auto-setup complete.");

        // ── Step 2: Status monitor (every 5 s to avoid log spam) ───────
        while (true)
        {
            yield return new WaitForSeconds(5f);
            LogStatus();
        }
    }

    void LogStatus()
    {
        if (_fm == null) return;

        float[] bn  = _fBNProbs?.GetValue(_fm)  as float[];
        float[] eff = _fEffProbs?.GetValue(_fm) as float[];
        int     wi  = _fWorstIdx != null ? (int)_fWorstIdx.GetValue(_fm) : -1;
        var     dep = _fDepFeats?.GetValue(_fm)  as List<MachineDependencyFeatures>;

        if (bn == null || eff == null)
        {
            Debug.Log("[Patcher] Waiting for first prediction cycle (30 s window filling).");
            return;
        }

        // Verify GlobalSummary is alive (FactoryManager builds it internally)
        bool hasSummary = FindAnyObjectByType<FactoryGlobalSummary>() != null;
        Debug.Log($"[Patcher] OK — BN[{wi}]={bn[Mathf.Clamp(wi,0,bn.Length-1)]:F2}" +
                  $" | Eff[0]={eff[0]:F1}%" +
                  $" | Deps={(dep?.Count.ToString() ?? "null")}" +
                  $" | GlobalSummary={hasSummary}");
    }

    // ── Helpers ────────────────────────────────────────────────────────

    static void EnsureSceneObject<T>(string name) where T : Component
    {
        if (FindAnyObjectByType<T>() != null) return;
        var go = new GameObject(name);
        go.AddComponent<T>();
        Debug.Log($"[Patcher] Created {name} ({typeof(T).Name}).");
    }

    static void EnsureLSTM()
    {
        if (FindAnyObjectByType<SentisLSTMInference>() != null) return;
        var go = new GameObject("SentisLSTM");
        go.AddComponent<SentisLSTMInference>();
        Debug.Log("[Patcher] Created SentisLSTM (SentisLSTMInference). " +
                  "Assign the lstm_sentis ModelAsset in Inspector to enable LSTM inference.");
    }
}
