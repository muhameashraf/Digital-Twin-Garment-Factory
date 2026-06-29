using UnityEngine;
using System.Collections.Generic;

public class MachineData : MonoBehaviour
{
    // Global registry — MQTT looks up runtime machine instances by stationID instantly
    public static Dictionary<string, MachineData> Registry = new Dictionary<string, MachineData>();

    [Header("Static Config")]
    [Tooltip("Drag the .asset file for this machine here")]
    public MachineConfig config;

    [Header("Live Machine State")]
    [Tooltip("The operational status updated via MQTT (Running, Idle, Fault).")]
    public string status = "Idle"; // Still kept locally as it governs UI color states dynamically

    [Header("UI Reference")]
    public MachineInfoUI infoUI;

    // ── Clean Passthrough Properties ──────────────────────────
    // Lets MachineInfoUI and Global Managers read config fields safely
    public string StationID     => config != null ? config.stationID     : "N/A";
    public string StationName   => config != null ? config.stationName   : "Unnamed";
    public string WorkerName    => config != null ? config.workerName    : "Unassigned";
    public string OperationType => config != null ? config.operationType : "N/A";
    public string Style         => config != null ? config.style         : "N/A";
    public int    TotalFinished => config != null ? config.totalFinished : 0;
    public int    WIP           => config != null ? config.wip           : 0;
    public float  Efficiency    => config != null ? config.efficiency    : 0f;
    // ─────────────────────────────────────────────────────────

    private void Awake()
    {
        if (infoUI == null)
            infoUI = GetComponentInChildren<MachineInfoUI>(true);

        if (config == null)
        {
            Debug.LogError($"[MachineData] '{gameObject.name}' has no MachineConfig assigned.");
            return;
        }

        // Clone the config to protect the hard-drive asset file from runtime changes
        config = Instantiate(config);

        // Catch the most common setup mistake early: forgetting to set a unique
        // stationID (or leaving the default placeholder from MachineConfig).
        // A blank or "ST-xx" stationID means MQTT messages can never route to
        // this machine, and multiple machines sharing it would silently collide
        // in the Registry below (only the first one ever gets registered).
        if (string.IsNullOrWhiteSpace(config.stationID) || config.stationID == "ST-xx")
        {
            Debug.LogError($"[MachineData] '{gameObject.name}' has an invalid/placeholder stationID ('{config.stationID}'). Set a unique stationID matching its MQTT topic.");
            return;
        }

        if (!Registry.ContainsKey(config.stationID))
            Registry.Add(config.stationID, this);
        else
            Debug.LogWarning($"[MachineData] Duplicate stationID '{config.stationID}' on '{gameObject.name}' — MQTT updates for this ID will only reach '{Registry[config.stationID].gameObject.name}'.");
    }

    private void OnDestroy()
    {
        if (config != null && Registry.ContainsKey(config.stationID))
            Registry.Remove(config.stationID);
    }
}