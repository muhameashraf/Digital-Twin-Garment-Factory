using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

/// <summary>
/// Drives all panels in Scene_MainMenu.
/// Panels: ModeSelection, MQTTConnectionConfig, HTTPSConnectionConfig,
///         LocalConnectionConfig, ExecutionMode.
/// </summary>
public class MainMenuController : MonoBehaviour
{
    // ── Panels ────────────────────────────────────────────────
    [Header("Panels")]
    [SerializeField] private GameObject panelModeSelection;
    [SerializeField] private GameObject panelMQTTConnectionConfig;
    [SerializeField] private GameObject panelHTTPSConnectionConfig;
    [SerializeField] private GameObject panelLocalConnectionConfig;
    [SerializeField] private GameObject panelExecutionMode;

    // ── MQTT panel ────────────────────────────────────────────
    [Header("MQTT Panel")]
    [SerializeField] private TMP_InputField mqttAddressInput;
    [SerializeField] private TMP_InputField mqttPortInput;
    [SerializeField] private TMP_InputField mqttUsernameInput;
    [SerializeField] private TMP_InputField mqttPasswordInput;
    [SerializeField] private TMP_Text       mqttInfoText;

    // ── HTTPS / WS panel ──────────────────────────────────────
    [Header("HTTPS / WS Panel")]
    [SerializeField] private TMP_InputField httpsAddressInput;
    [SerializeField] private TMP_InputField httpsApiKeyInput;
    [SerializeField] private TMP_Text       httpsInfoText;

    // ── Local panel ───────────────────────────────────────────
    [Header("Local Panel")]
    [SerializeField] private TMP_InputField localPathInput;
    [SerializeField] private TMP_InputField localPasswordInput;
    [SerializeField] private TMP_Text       localInfoText;

    // ── PlayerPrefs keys (passwords / API keys NEVER saved) ───
    private const string PREFS_MQTT_HOST  = "MQTT_Host";
    private const string PREFS_MQTT_PORT  = "MQTT_Port";
    private const string PREFS_MQTT_USER  = "MQTT_Username";
    private const string PREFS_HTTPS_URI  = "HTTPS_URI";
    private const string PREFS_LOCAL_PATH = "Local_Path";

    // ── State ─────────────────────────────────────────────────
    private bool      _isConnecting;
    private Coroutine _advanceCoroutine;
    private TMP_Text  _activeInfoText;   // which panel's info is currently shown

    private bool _mqttPasswordVisible;
    private bool _httpsApiKeyVisible;
    private bool _localPasswordVisible;

    // ── Lifecycle ─────────────────────────────────────────────

    private void Start()
    {
        SetPasswordMask(mqttPasswordInput,  masked: true);
        SetPasswordMask(httpsApiKeyInput,   masked: true);
        SetPasswordMask(localPasswordInput, masked: true);
        ConfigurePanelState(panelModeSelection);
    }

    // ── Mode-selection buttons ────────────────────────────────

    public void OnClickSelectMQTT()
    {
        AppStateManager.Instance.CurrentMode = ConnectionMode.MQTT;
        LoadSavedMQTTFields();
        _activeInfoText = mqttInfoText;
        ClearInfo(mqttInfoText);
        ConfigurePanelState(panelMQTTConnectionConfig);
    }

    public void OnClickSelectHTTPS()
    {
        AppStateManager.Instance.CurrentMode = ConnectionMode.HTTPS_WS;
        LoadSavedHTTPSFields();
        _activeInfoText = httpsInfoText;
        ClearInfo(httpsInfoText);
        ConfigurePanelState(panelHTTPSConnectionConfig);
    }

    public void OnClickSelectLocal()
    {
        AppStateManager.Instance.CurrentMode = ConnectionMode.Local;
        LoadSavedLocalFields();
        _activeInfoText = localInfoText;
        ClearInfo(localInfoText);
        ConfigurePanelState(panelLocalConnectionConfig);
    }

    public void OnClickSelectDemo()
    {
        AppStateManager.Instance.CurrentMode = ConnectionMode.Demo;
        DataBroker.Instance.ConnectDemo();
        ConfigurePanelState(panelExecutionMode);
    }

    // ── MQTT connect (Btn_EstablishConnection in MQTT panel) ──

    public void OnClickMQTTConnect()
    {
        if (_isConnecting) { PrintInfo(mqttInfoText, "Already connecting - please wait..."); return; }

        string host = mqttAddressInput != null ? mqttAddressInput.text.Trim() : "";
        if (string.IsNullOrWhiteSpace(host))
        {
            PrintInfo(mqttInfoText, "<color=yellow>Broker address cannot be blank.</color>");
            return;
        }

        int port = 1883;
        if (mqttPortInput != null && !string.IsNullOrWhiteSpace(mqttPortInput.text))
        {
            if (!int.TryParse(mqttPortInput.text.Trim(), out port) || port < 1 || port > 65535)
            {
                PrintInfo(mqttInfoText, "<color=yellow>Port must be 1-65535. Leave blank for default (1883).</color>");
                return;
            }
        }

        string username = mqttUsernameInput != null ? mqttUsernameInput.text.Trim() : "";
        string password = mqttPasswordInput != null ? mqttPasswordInput.text        : "";

        PlayerPrefs.SetString(PREFS_MQTT_HOST, host);
        PlayerPrefs.SetString(PREFS_MQTT_PORT, port.ToString());
        PlayerPrefs.SetString(PREFS_MQTT_USER, username);
        PlayerPrefs.Save();

        _isConnecting = true;
        PrintInfo(mqttInfoText,
            $"Connecting to MQTT broker...\n" +
            $"  Host: {host}\n" +
            $"  Port: {port}\n" +
            (string.IsNullOrEmpty(username) ? "  Auth: anonymous\n" : $"  User: {username}\n"));

        DataBroker.OnConnectSucceeded += HandleConnectSucceeded;
        DataBroker.OnConnectFailed    += HandleConnectFailed;
        DataBroker.Instance.ConnectMQTT(host, port, username, password);
    }

    // ── HTTPS / WS connect (Btn_EstablishConnection in HTTPS panel)

    public void OnClickHTTPSConnect()
    {
        if (_isConnecting) { PrintInfo(httpsInfoText, "Already connecting - please wait..."); return; }

        string uri    = httpsAddressInput != null ? httpsAddressInput.text.Trim() : "";
        string apiKey = httpsApiKeyInput  != null ? httpsApiKeyInput.text.Trim()  : "";

        if (string.IsNullOrWhiteSpace(uri))
        {
            PrintInfo(httpsInfoText,
                "<color=yellow>Server URI cannot be blank.\nExample: https://api.example.com  or  ws://192.168.1.10:8080</color>");
            return;
        }

        string protocol = HttpsConnectionManager.DetectProtocol(uri);

        PlayerPrefs.SetString(PREFS_HTTPS_URI, uri);
        PlayerPrefs.Save();

        _isConnecting = true;
        PrintInfo(httpsInfoText,
            $"[{protocol}] Connecting...\n" +
            $"  URI: {uri}\n" +
            (string.IsNullOrEmpty(apiKey) ? "  API key: none\n" : "  API key: provided\n"));

        DataBroker.OnConnectSucceeded += HandleConnectSucceeded;
        DataBroker.OnConnectFailed    += HandleConnectFailed;
        DataBroker.Instance.ConnectHTTPS(uri, apiKey);
    }

    // ── Local connect (Btn_Connect in Local panel) ────────────

    public void OnClickLocalConnect()
    {
        if (_isConnecting) { PrintInfo(localInfoText, "Already connecting - please wait..."); return; }

        string path     = localPathInput     != null ? localPathInput.text.Trim()     : "";
        string password = localPasswordInput != null ? localPasswordInput.text.Trim() : "";

        if (string.IsNullOrWhiteSpace(path))
        {
            PrintInfo(localInfoText, "<color=yellow>Dataset path cannot be blank.</color>");
            return;
        }

        PlayerPrefs.SetString(PREFS_LOCAL_PATH, path);
        PlayerPrefs.Save();

        _isConnecting = true;
        PrintInfo(localInfoText, $"Opening local dataset...\n  Path: {path}");

        DataBroker.OnConnectSucceeded += HandleConnectSucceeded;
        DataBroker.OnConnectFailed    += HandleConnectFailed;
        DataBroker.Instance.ConnectLocal(path, password);
    }

    // ── Password / API key toggles ────────────────────────────

    public void OnClickToggleMQTTPassword()
    {
        _mqttPasswordVisible = !_mqttPasswordVisible;
        SetPasswordMask(mqttPasswordInput, masked: !_mqttPasswordVisible);
    }

    public void OnClickToggleHTTPSApiKey()
    {
        _httpsApiKeyVisible = !_httpsApiKeyVisible;
        SetPasswordMask(httpsApiKeyInput, masked: !_httpsApiKeyVisible);
    }

    public void OnClickToggleLocalPassword()
    {
        _localPasswordVisible = !_localPasswordVisible;
        SetPasswordMask(localPasswordInput, masked: !_localPasswordVisible);
    }

    // ── Execution mode buttons ────────────────────────────────

    /// <summary>Loads the 3D walkable sewing-line scene.</summary>
    public void OnClickLoadLiveScene()
    {
        SceneManager.LoadScene("Live_scene");
    }

    /// <summary>Loads the 2D dashboard scene (exported Unity project).</summary>
/// <summary>Loads the 2D dashboard scene (exported Unity project).</summary>
public void OnClickLoadDashboardScene()
    {
        const string sceneName = "Scene_DashBoard";
        if (!IsSceneInBuild(sceneName))
        {
            Debug.LogWarning($"[Menu] '{sceneName}' is not in Build Settings.");
            NotificationManager.Notify("Dashboard scene not in Build Settings yet.", NotificationKind.Warning);
            return;
        }
        SceneManager.LoadScene(sceneName);
    }

    private static bool IsSceneInBuild(string sceneName)
    {
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCountInBuildSettings; i++)
        {
            string path = UnityEngine.SceneManagement.SceneUtility.GetScenePathByBuildIndex(i);
            if (System.IO.Path.GetFileNameWithoutExtension(path) == sceneName)
                return true;
        }
        return false;
    }

    // ── Back buttons (all panels) ─────────────────────────────

    public void OnClickReturnToSelectionPanel()
    {
        if (_isConnecting)
        {
            DataBroker.Instance?.CancelReconnect();
            MqttMachineReceiver.Instance?.Disconnect();
            _isConnecting = false;
        }

        UnsubscribeConnectEvents();

        if (_advanceCoroutine != null)
        {
            StopCoroutine(_advanceCoroutine);
            _advanceCoroutine = null;
        }

        _activeInfoText = null;
        ConfigurePanelState(panelModeSelection);
    }

    // ── Connect result handlers ───────────────────────────────

    private void HandleConnectSucceeded()
    {
        UnsubscribeConnectEvents();
        _isConnecting = false;

        ConnectionMode mode = AppStateManager.Instance.CurrentMode;

        if (mode == ConnectionMode.MQTT)
        {
            string host = mqttAddressInput != null ? mqttAddressInput.text : "broker";
            PrintInfo(mqttInfoText, $"<color=green>Connected to MQTT broker at {host}</color>\n");

            string testResult = MqttMachineReceiver.Instance != null
                ? MqttMachineReceiver.Instance.PublishTest()
                : "  <color=red>(MQTT client unavailable)</color>";
            AppendInfo(mqttInfoText, testResult + "\n\nProceeding in 2s...");
        }
        else if (mode == ConnectionMode.HTTPS_WS)
        {
            string uri      = httpsAddressInput != null ? httpsAddressInput.text : "server";
            string protocol = HttpsConnectionManager.DetectProtocol(uri);
            PrintInfo(httpsInfoText,
                $"<color=green>[{protocol}] Connected to {uri}</color>\n\nProceeding in 2s...");
        }
        else if (mode == ConnectionMode.Local)
        {
            PrintInfo(localInfoText,
                "<color=green>Local dataset opened successfully</color>\n\nProceeding in 2s...");
        }

        _advanceCoroutine = StartCoroutine(AdvanceToExecutionPanel(2f));
    }

    private IEnumerator AdvanceToExecutionPanel(float delay)
    {
        yield return new WaitForSeconds(delay);
        _advanceCoroutine = null;
        ConfigurePanelState(panelExecutionMode);
    }

    private void HandleConnectFailed(string reason)
    {
        UnsubscribeConnectEvents();
        _isConnecting = false;

        ConnectionMode mode = AppStateManager.Instance.CurrentMode;
        string hint         = BuildFailureHint(reason, mode);
        PrintInfo(_activeInfoText,
            $"<color=red>Connection failed\n\nReason: {reason}\n\n{hint}</color>");
    }

    private void UnsubscribeConnectEvents()
    {
        DataBroker.OnConnectSucceeded -= HandleConnectSucceeded;
        DataBroker.OnConnectFailed    -= HandleConnectFailed;
    }

    private void OnDestroy()
    {
        _isConnecting = false;
        UnsubscribeConnectEvents();
        if (_advanceCoroutine != null) StopCoroutine(_advanceCoroutine);
    }

    // ── Internals ─────────────────────────────────────────────

    private void ConfigurePanelState(GameObject activePanel)
    {
        panelModeSelection.SetActive           (activePanel == panelModeSelection);
        panelMQTTConnectionConfig.SetActive    (activePanel == panelMQTTConnectionConfig);
        panelHTTPSConnectionConfig.SetActive   (activePanel == panelHTTPSConnectionConfig);
        panelLocalConnectionConfig.SetActive   (activePanel == panelLocalConnectionConfig);
        panelExecutionMode.SetActive           (activePanel == panelExecutionMode);
    }

    private void LoadSavedMQTTFields()
    {
        if (mqttAddressInput  != null) mqttAddressInput.text  = PlayerPrefs.GetString(PREFS_MQTT_HOST, "");
        if (mqttPortInput     != null) mqttPortInput.text     = PlayerPrefs.GetString(PREFS_MQTT_PORT, "");
        if (mqttUsernameInput != null) mqttUsernameInput.text = PlayerPrefs.GetString(PREFS_MQTT_USER, "");
        // Password never loaded
    }

    private void LoadSavedHTTPSFields()
    {
        if (httpsAddressInput != null) httpsAddressInput.text = PlayerPrefs.GetString(PREFS_HTTPS_URI, "");
        // API key never loaded
    }

    private void LoadSavedLocalFields()
    {
        if (localPathInput != null) localPathInput.text = PlayerPrefs.GetString(PREFS_LOCAL_PATH, "");
        // Password never loaded
    }

    private static void SetPasswordMask(TMP_InputField field, bool masked)
    {
        if (field == null) return;
        field.inputType = masked
            ? TMP_InputField.InputType.Password
            : TMP_InputField.InputType.Standard;
        field.ForceLabelUpdate();
    }

    private static void PrintInfo(TMP_Text target, string msg)
    {
        if (target != null) target.text = msg;
        Debug.Log($"[Menu/Info] {msg}");
    }

    private static void AppendInfo(TMP_Text target, string msg)
    {
        if (target != null) target.text += msg;
    }

    private static void ClearInfo(TMP_Text target)
    {
        if (target != null) target.text = string.Empty;
    }

    private static string BuildFailureHint(string reason, ConnectionMode mode)
    {
        if (string.IsNullOrEmpty(reason)) return "Check server status and network connectivity.";
        string r = reason.ToLowerInvariant();

        if (r.Contains("connection refused"))
            return "Possible causes:\n" +
                   (mode == ConnectionMode.MQTT
                       ? "  * Wrong port (default: 1883, TLS: 8883)\n"
                       : "  * Wrong port or endpoint path\n") +
                   "  * Server is not running\n" +
                   "  * Firewall is blocking the port";

        if (r.Contains("timed out") || r.Contains("timeout"))
            return "Possible causes:\n" +
                   "  * IP address is unreachable\n" +
                   "  * Firewall is blocking the port\n" +
                   "  * Device is on a different subnet";

        if (r.Contains("no such host") || r.Contains("name or service") || r.Contains("getaddrinfo"))
            return "Possible causes:\n" +
                   "  * Hostname cannot be resolved - try the IP directly\n" +
                   "  * Typo in the address";

        if (r.Contains("auth") || r.Contains("not authorised") || r.Contains("unauthorized") || r.Contains("401"))
            return "Possible causes:\n" +
                   "  * Wrong username or password\n" +
                   "  * API key is invalid or expired";

        if (r.Contains("ssl") || r.Contains("tls") || r.Contains("certificate"))
            return "Possible causes:\n" +
                   "  * Certificate validation failed\n" +
                   "  * Try http:// instead of https:// for local testing";

        if (r.Contains("not found") || r.Contains("404"))
            return "Possible causes:\n" +
                   "  * Wrong endpoint path in the URI\n" +
                   "  * API version mismatch";

        return "Check server status and network connectivity.";
    }
}
