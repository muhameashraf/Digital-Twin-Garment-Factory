using UnityEngine;

// Right-click in Project → Create → Digital Twin → Machine Config
// Create one .asset file per sewing machine
[CreateAssetMenu(fileName = "NewMachineConfig", menuName = "Digital Twin/Machine Config")]
public class MachineConfig : ScriptableObject
{
    [Header("Station Identity")]
    [Tooltip("Must match MQTT topic ID exactly. e.g. ST-xx")]
    public string stationID   = "ST-xx";
    public string stationName = "Sewing Station x";

    [Header("Shift Data")]
    [Tooltip("Currently assigned worker. AI model may suggest a change.")]
    public string workerName = "Ahmed Hassan";
    public string operationType = "Sleeve Attaching"; // e.g., Side Seam, Hemming
    public string style         = "Polo Shirt XL";    // Current production garment style

    [Header("Production Metrics")]
    public int totalFinished = 0;
    public int wip           = 0;     // Work In Progress
    [Range(0f, 100f)] 
    public float efficiency  = 85.5f; // Expressed as a percentage
}
