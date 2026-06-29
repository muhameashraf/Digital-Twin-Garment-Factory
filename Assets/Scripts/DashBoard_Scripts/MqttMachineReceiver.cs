using UnityEngine;
using System;
using System.Text;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using M2MqttUnity;
using uPLibrary.Networking.M2Mqtt.Messages;

public class MqttMachineReceiver : M2MqttUnityClient
{
    [Header("Topics")]
    [Tooltip("Live machine data. e.g. factory/machines/+/status")]
    [SerializeField] private string topicWildcard = "factory/machines/+/status";

    [System.Serializable]
    public class MqttPayload
    {
        public string workerName;       // optional: who is operating this station
        public string operationType;
        public string style;
        public int    totalFinished;
        public int    wip;
        public float  efficiency;
        public string status;
    }

    // All keys we expect in a /status payload.
    private static readonly HashSet<string> s_KnownPayloadKeys = new HashSet<string>
    {
        "workerName", "operationType", "style", "totalFinished", "wip", "efficiency", "status"
    };

    // ── Singleton ─────────────────────────────────────────────
    public static MqttMachineReceiver Instance { get; private set; }

    protected override void Start()
    {
        Instance = this;
        base.Start();
    }

    // ── Connection lifecycle ──────────────────────────────────

    protected override void OnConnected()
    {
        base.OnConnected();
        Debug.Log("<color=#00E676><b>[MQTT]</b> Broker connected successfully.</color>");
        DataBroker.Instance?.NotifyConnectSucceeded();
    }

    protected override void OnConnectionFailed(string errorMessage)
    {
        base.OnConnectionFailed(errorMessage);
        string detail = $"{errorMessage}  (host={brokerAddress}, port={brokerPort})";
        Debug.LogWarning($"<color=red><b>[MQTT]</b> Connection failed: {detail}</color>");
        DataBroker.Instance?.NotifyConnectFailed(detail);
    }

    protected override void OnConnectionLost()
    {
        base.OnConnectionLost();
        Debug.LogWarning("<color=red><b>[MQTT]</b> Connection lost unexpectedly.</color>");
        DataBroker.Instance?.HandleDisconnect();
    }

    protected override void SubscribeTopics()
    {
        if (client != null && client.IsConnected)
        {
            client.Subscribe(
                new string[] { topicWildcard },
                new byte[]   { MqttMsgBase.QOS_LEVEL_AT_MOST_ONCE }
            );
            Debug.Log($"<color=#00C2FF><b>[MQTT]</b> Subscribed to: {topicWildcard}</color>");
        }
    }

    protected override void UnsubscribeTopics()
    {
        if (client != null && client.IsConnected)
        {
            client.Unsubscribe(new string[] { topicWildcard });
            Debug.Log("<color=#61788F><b>[MQTT]</b> Unsubscribed.</color>");
        }
    }

    // ── Message routing ───────────────────────────────────────

    protected override void DecodeMessage(string topic, byte[] message)
    {
        base.DecodeMessage(topic, message);
        string json = Encoding.UTF8.GetString(message);
        Debug.Log($"<color=#E0F0FF><b>[MQTT]</b> {topic} | {json}</color>");

        try
        {
            string[] parts = topic.Split('/');
            if (parts.Length < 3) { Debug.LogWarning($"[MQTT] Bad topic structure: '{topic}'"); return; }
            string stationId = parts[2];

            if (!MachineData.Registry.TryGetValue(stationId, out MachineData machine))
            {
                Debug.LogWarning($"[MQTT] Active machine object not found for ID: '{stationId}'");
                return;
            }

            if (topic.EndsWith("/status"))
                HandleStatusMessage(machine, json);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[MQTT] JSON Parse error: {ex.Message}");
        }
    }

    // ── Status message handler ────────────────────────────────

    private void HandleStatusMessage(MachineData machine, string json)
    {
        WarnUnrecognizedKeys(json, machine.StationID);

        MqttPayload payload = JsonUtility.FromJson<MqttPayload>(json);
        if (payload == null) { WarnAndNotify($"Could not parse payload for {machine.StationID}."); return; }

        if (machine.config != null)
        {
            if (HasKey(json, "workerName"))
            {
                if (HasValidStringValue(json, "workerName") && !string.IsNullOrWhiteSpace(payload.workerName))
                    machine.config.workerName = payload.workerName;
                else
                    WarnAndNotify($"'{machine.StationID}' workerName: expected non-empty string");
            }
            if (HasKey(json, "operationType"))
            {
                if (HasValidStringValue(json, "operationType") && !string.IsNullOrWhiteSpace(payload.operationType))
                    machine.config.operationType = payload.operationType;
                else
                    WarnAndNotify($"'{machine.StationID}' operationType: expected non-empty string, got '{payload.operationType}'");
            }
            if (HasKey(json, "style"))
            {
                if (HasValidStringValue(json, "style") && !string.IsNullOrWhiteSpace(payload.style))
                    machine.config.style = payload.style;
                else
                    WarnAndNotify($"'{machine.StationID}' style: expected non-empty string, got '{payload.style}'");
            }
            if (HasKey(json, "totalFinished"))
            {
                if (HasValidIntValue(json, "totalFinished") && payload.totalFinished >= 0)
                    machine.config.totalFinished = payload.totalFinished;
                else
                    WarnAndNotify($"'{machine.StationID}' totalFinished: expected int >= 0, got '{payload.totalFinished}'");
            }
            if (HasKey(json, "wip"))
            {
                if (HasValidIntValue(json, "wip") && payload.wip >= 0)
                    machine.config.wip = payload.wip;
                else
                    WarnAndNotify($"'{machine.StationID}' wip: expected int >= 0, got '{payload.wip}'");
            }
            if (HasKey(json, "efficiency"))
            {
                if (HasValidFloatValue(json, "efficiency") && payload.efficiency >= 0f && payload.efficiency <= 100f)
                    machine.config.efficiency = payload.efficiency;
                else
                    WarnAndNotify($"'{machine.StationID}' efficiency: expected float 0-100, got '{payload.efficiency}'");
            }
        }

        if (HasKey(json, "status"))
        {
            if (HasValidStringValue(json, "status") && IsValidStatus(payload.status))
                machine.status = payload.status;
            else
                WarnAndNotify($"'{machine.StationID}' status: expected Running|Idle|Fault, got '{payload.status}'");
        }

        Debug.Log($"<color=#00E676><b>[MQTT STATUS]</b> {machine.StationID} updated. " +
                  $"State: {machine.status} | Eff: {machine.Efficiency}%</color>");

        if (machine.infoUI != null && machine.infoUI.gameObject.activeSelf)
            machine.infoUI.UpdateData(machine);
    }

    // ── Test publish ──────────────────────────────────────────

    public string PublishTest()
    {
        if (client == null || !client.IsConnected)
            return "  <color=red>Test publish skipped: client not connected.</color>";

        string topic = "factory/test/ping";
        string json  = $"{{\"ping\":\"unity_client\",\"ts\":\"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}\"}}";
        try
        {
            client.Publish(topic, Encoding.UTF8.GetBytes(json),
                MqttMsgBase.QOS_LEVEL_AT_MOST_ONCE, false);
            Debug.Log($"<color=#00E676>[MQTT] Test publish -> {topic}: {json}</color>");
            return $"  Test publish sent\n  Topic: {topic}\n  Payload: {json}";
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[MQTT] Test publish failed: {ex.Message}");
            return $"  <color=red>Test publish failed: {ex.Message}</color>";
        }
    }

    // ── Editor context menus ──────────────────────────────────

    [ContextMenu("Inject Mock Running (ST-01)")]
    public void TestMockRunning()
    {
        string j = "{\"workerName\":\"Ahmed Hassan\",\"operationType\":\"Sleeve Attaching\",\"style\":\"Polo Shirt XL\",\"totalFinished\":24,\"wip\":4,\"efficiency\":91.2,\"status\":\"Running\"}";
        DecodeMessage("factory/machines/ST-01/status", Encoding.UTF8.GetBytes(j));
    }

    [ContextMenu("Inject Mock Idle (ST-01)")]
    public void TestMockIdle()
    {
        string j = "{\"operationType\":\"Sleeve Attaching\",\"style\":\"Polo Shirt XL\",\"totalFinished\":24,\"wip\":0,\"efficiency\":78.5,\"status\":\"Idle\"}";
        DecodeMessage("factory/machines/ST-01/status", Encoding.UTF8.GetBytes(j));
    }

    [ContextMenu("Inject Mock Fault (ST-01)")]
    public void TestMockFault()
    {
        string j = "{\"operationType\":\"Sleeve Attaching\",\"style\":\"Polo Shirt XL\",\"totalFinished\":24,\"wip\":1,\"efficiency\":45.0,\"status\":\"Fault\"}";
        DecodeMessage("factory/machines/ST-01/status", Encoding.UTF8.GetBytes(j));
    }

    // ── Validation helpers ────────────────────────────────────

    private static void WarnUnrecognizedKeys(string json, string stationId)
    {
        MatchCollection matches = Regex.Matches(json, "\"(\\w+)\"\\s*:");
        foreach (Match m in matches)
        {
            string key = m.Groups[1].Value;
            if (!s_KnownPayloadKeys.Contains(key))
                WarnAndNotify($"'{stationId}' unrecognized key '{key}'. " +
                              "Known: workerName, operationType, style, totalFinished, wip, efficiency, status");
        }
    }

    private static void WarnAndNotify(string message)
    {
        Debug.LogWarning($"[MQTT] {message}");
        NotificationManager.Notify(message, NotificationKind.Warning);
    }

    private static bool HasValidStringValue(string json, string key)
        => Regex.IsMatch(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*\"");

    private static bool HasValidIntValue(string json, string key)
        => Regex.IsMatch(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*-?\\d+(?![.\\d])");

    private static bool HasValidFloatValue(string json, string key)
        => Regex.IsMatch(json, $"\"{Regex.Escape(key)}\"\\s*:\\s*-?\\d+\\.?\\d*");

    private static bool HasKey(string json, string key)
        => json.Contains("\"" + key + "\"");

    private static bool IsValidStatus(string status)
        => status == "Running" || status == "Idle" || status == "Fault";
}
