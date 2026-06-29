using UnityEngine;
using System;
using System.Collections;

public class DataBroker : MonoBehaviour
{
    public static DataBroker Instance { get; private set; }

    public string LastKnownDashboardData { get; private set; } = "{}";

    // ── Events ────────────────────────────────────────────────
    public static event Action            OnConnectionLost;
    public static event Action            OnConnectSucceeded;
    public static event Action<string>    OnConnectFailed;
    public static event Action<string>    OnDataUpdated;

    // ── Reconnect state (MQTT only) ───────────────────────────
    private const float RECONNECT_INTERVAL = 5f;
    private Coroutine   _reconnectCoroutine;

    // Cached MQTT credentials for auto-reconnect
    private string _mqttHost;
    private int    _mqttPort     = 1883;
    // Cached HTTP/WS credentials for auto-reconnect
    private string _httpsUri    = "";
    private string _httpsApiKey = "";

    private string _mqttUsername = "";
    private string _mqttPassword = "";

    // ── Lifecycle ─────────────────────────────────────────────
    private void Awake()
    {
        if (Instance == null) { Instance = this; DontDestroyOnLoad(gameObject); }
        else                  { Destroy(gameObject); }
    }

    // ── Connection entry points (called from MainMenuController) ──

    public void ConnectMQTT(string host, int port, string username, string password)
    {
        _mqttHost     = host;
        _mqttPort     = port;
        _mqttUsername = username;
        _mqttPassword = password;

        if (MqttMachineReceiver.Instance == null)
        {
            NotifyConnectFailed("[MQTT] Client not found in scene.");
            return;
        }

        AppStateManager.Instance.IsConnected = false;
        MqttMachineReceiver.Instance.Disconnect();

        MqttMachineReceiver.Instance.brokerAddress = host;
        MqttMachineReceiver.Instance.brokerPort    = port;

        // Apply credentials if provided; leave defaults if blank
        if (!string.IsNullOrEmpty(username))
            MqttMachineReceiver.Instance.mqttUserName = username;
        if (!string.IsNullOrEmpty(password))
            MqttMachineReceiver.Instance.mqttPassword = password;

        MqttMachineReceiver.Instance.Connect();
    }

public void ConnectHTTPS(string uri, string apiKey)
    {
        _httpsUri    = uri;
        _httpsApiKey = apiKey;
        AppStateManager.Instance.IsConnected = false;

        if (HttpsConnectionManager.Instance == null)
        {
            NotifyConnectFailed("[HTTP/WS] HttpsConnectionManager not found in scene.");
            return;
        }

        HttpsConnectionManager.Instance.Connect(uri, apiKey);
    }

public void ConnectLocal(string path, string password)
    {
        AppStateManager.Instance.IsConnected = false;

        if (LocalDatabaseManager.Instance == null)
        {
            NotifyConnectFailed("[LocalDB] LocalDatabaseManager not found in scene.");
            return;
        }

        LocalDatabaseManager.Instance.Connect(path, password);
    }

    public void ConnectDemo()
    {
        AppStateManager.Instance.IsConnected = true;
        // Demo mode: mark as connected; MainMenuController advances immediately
        // without needing OnConnectSucceeded (no async step)
    }

    // ── Incoming data ─────────────────────────────────────────
    public void OnIncomingDataReceived(string rawJson)
    {
        if (AppStateManager.Instance.CurrentMode == ConnectionMode.Demo) return;
        LastKnownDashboardData = rawJson;
        OnDataUpdated?.Invoke(rawJson);
    }

    // ── Connection result callbacks (called by receivers) ─────
    public void NotifyConnectSucceeded()
    {
        AppStateManager.Instance.IsConnected = true;
        CancelReconnect();
        OnConnectSucceeded?.Invoke();

        string label = AppStateManager.Instance.CurrentMode switch
        {
            ConnectionMode.MQTT     => "MQTT",
            ConnectionMode.HTTPS_WS => "HTTP/WS",
            ConnectionMode.Local    => "Local",
            _                       => "Demo"
        };
        NotificationManager.Notify($"{label} connected", NotificationKind.Success);
    }

    public void NotifyConnectFailed(string reason)
    {
        AppStateManager.Instance.IsConnected = false;
        OnConnectFailed?.Invoke(reason);
    }

public void HandleDisconnect()
    {
        AppStateManager.Instance.IsConnected = false;
        OnConnectionLost?.Invoke();

        var mode  = AppStateManager.Instance.CurrentMode;
        string label = mode == ConnectionMode.MQTT ? "MQTT"
                     : mode == ConnectionMode.HTTPS_WS ? "HTTP/WS"
                     : "connection";
        NotificationManager.Notify($"{label} lost", NotificationKind.Error);

        // Auto-reconnect for MQTT and HTTP/WS
        if (mode == ConnectionMode.MQTT || mode == ConnectionMode.HTTPS_WS)
            StartReconnectLoop();
    }

    // ── Auto-reconnect (MQTT only) ────────────────────────────
    private void StartReconnectLoop()
    {
        if (_reconnectCoroutine != null) return;
        _reconnectCoroutine = StartCoroutine(ReconnectLoop());
    }

    public void CancelReconnect()
    {
        if (_reconnectCoroutine == null) return;
        StopCoroutine(_reconnectCoroutine);
        _reconnectCoroutine = null;
    }

private IEnumerator ReconnectLoop()
    {
        while (!AppStateManager.Instance.IsConnected)
        {
            yield return new WaitForSeconds(RECONNECT_INTERVAL);

            var mode = AppStateManager.Instance.CurrentMode;

            if (mode == ConnectionMode.MQTT)
            {
                Debug.Log($"[DataBroker] Retrying MQTT -> {_mqttHost}:{_mqttPort}...");
                ConnectMQTT(_mqttHost, _mqttPort, _mqttUsername, _mqttPassword);
            }
            else if (mode == ConnectionMode.HTTPS_WS)
            {
                if (!string.IsNullOrEmpty(_httpsUri))
                {
                    Debug.Log($"[DataBroker] Retrying HTTP/WS -> {_httpsUri}...");
                    ConnectHTTPS(_httpsUri, _httpsApiKey);
                }
            }
            else
            {
                _reconnectCoroutine = null;
                yield break;
            }
        }
        _reconnectCoroutine = null;
    }
}
