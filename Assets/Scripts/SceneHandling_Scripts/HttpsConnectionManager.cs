using UnityEngine;
using UnityEngine.Networking;
using System;
using System.Collections;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Handles HTTP REST polling and WebSocket (ws:// / wss://) connections.
/// Protocol is auto-detected from the URI prefix.
///
/// HTTP REST flow:
///   Connect() -> sends one GET to verify the endpoint is alive (200 = success)
///   Then starts a polling coroutine at <pollingIntervalSeconds>.
///   Each poll: GET <uri>  -> DataBroker.OnIncomingDataReceived(body)
///
/// WebSocket flow:
///   Connect() -> opens ClientWebSocket to the URI
///   Receives messages in a background Task and marshals them to the main thread.
///   A heartbeat ping is sent every <heartbeatIntervalSeconds> to detect silent drops.
///   On close/error: DataBroker.HandleDisconnect() -> DataBroker starts reconnect loop.
///
/// Auth: API key is sent as "Authorization: Bearer <key>" on every HTTP request
///       and as a "?api_key=<key>" query param on the WebSocket handshake URL
///       (change the header name/strategy here if your server differs).
/// </summary>
public class HttpsConnectionManager : MonoBehaviour
{
    // ── Singleton ────────────────────────────────────────────
    public static HttpsConnectionManager Instance { get; private set; }

    // ── Inspector tunables ────────────────────────────────────
    [Header("HTTP REST Settings")]
    [Tooltip("Seconds between GET polls when in HTTP/HTTPS mode.")]
    [SerializeField] private float pollingIntervalSeconds = 2f;

    [Tooltip("Seconds to wait for a connect/poll response before timing out.")]
    [SerializeField] private float httpTimeoutSeconds = 10f;

    [Header("WebSocket Settings")]
    [Tooltip("Seconds between heartbeat pings to detect silent disconnects.")]
    [SerializeField] private float heartbeatIntervalSeconds = 20f;

    [Tooltip("Seconds to wait for WS connection before timing out.")]
    [SerializeField] private float wsConnectTimeoutSeconds = 10f;

    [Tooltip("Allow self-signed / untrusted TLS certificates (useful on LAN). " +
             "NEVER enable in production builds.")]
    [SerializeField] private bool allowSelfSignedCerts = false;

    // ── Runtime state ─────────────────────────────────────────
    private string _uri;
    private string _apiKey;
    private string _protocol;

    // HTTP
    private Coroutine _pollCoroutine;

    // WebSocket
    private ClientWebSocket        _ws;
    private CancellationTokenSource _wsCts;
    private Coroutine              _heartbeatCoroutine;

    // Main-thread message queue from WS background task
    private readonly System.Collections.Generic.Queue<string> _wsMessageQueue
        = new System.Collections.Generic.Queue<string>();
    private readonly object _wsLock = new object();
    private bool _wsDisconnectedSignal;

    // ── Lifecycle ─────────────────────────────────────────────
    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void Update()
    {
        // Drain WS messages on the main thread
        lock (_wsLock)
        {
            while (_wsMessageQueue.Count > 0)
            {
                string msg = _wsMessageQueue.Dequeue();
                DataBroker.Instance?.OnIncomingDataReceived(msg);
            }

            if (_wsDisconnectedSignal)
            {
                _wsDisconnectedSignal = false;
                HandleWsDisconnect();
            }
        }
    }

    private void OnDestroy()
    {
        Disconnect();
    }

    // ── Public API ────────────────────────────────────────────

    public void Connect(string uri, string apiKey)
    {
        _uri     = uri;
        _apiKey  = apiKey;
        _protocol = DetectProtocol(uri);

        Debug.Log($"[{_protocol}] Connecting -> {uri}");

        switch (_protocol)
        {
            case "WebSocket":
            case "WebSocket-Secure":
                StartCoroutine(ConnectWebSocket());
                break;

            case "HTTPS":
            case "HTTP":
            default:
                StartCoroutine(ConnectHttp());
                break;
        }
    }

    public void Disconnect()
    {
        // Stop HTTP polling
        if (_pollCoroutine != null)
        {
            StopCoroutine(_pollCoroutine);
            _pollCoroutine = null;
        }

        // Stop heartbeat
        if (_heartbeatCoroutine != null)
        {
            StopCoroutine(_heartbeatCoroutine);
            _heartbeatCoroutine = null;
        }

        // Close WebSocket
        if (_ws != null)
        {
            _wsCts?.Cancel();
            try
            {
                if (_ws.State == WebSocketState.Open)
                    _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Disconnected", CancellationToken.None);
            }
            catch { /* ignore on shutdown */ }
            _ws.Dispose();
            _ws = null;
        }

        _wsCts?.Dispose();
        _wsCts = null;

        Debug.Log($"[{_protocol}] Disconnected.");
        _uri = _apiKey = _protocol = null;
    }

    // ── Protocol detection ────────────────────────────────────

    /// <summary>Called from MainMenuController to label UI messages correctly.</summary>
    public static string DetectProtocol(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return "HTTP";
        string l = uri.ToLowerInvariant();
        if (l.StartsWith("wss://"))   return "WebSocket-Secure";
        if (l.StartsWith("ws://"))    return "WebSocket";
        if (l.StartsWith("https://")) return "HTTPS";
        if (l.StartsWith("http://"))  return "HTTP";
        return "HTTP";
    }

    // ── HTTP REST ─────────────────────────────────────────────

    private IEnumerator ConnectHttp()
    {
        // One probe GET to confirm the endpoint responds
        using (var req = BuildGetRequest(_uri))
        {
            req.timeout = Mathf.RoundToInt(httpTimeoutSeconds);
            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
                Debug.Log($"[{_protocol}] Connected. Status {req.responseCode}");
                DataBroker.Instance?.NotifyConnectSucceeded();

                // Forward the first payload immediately
                string body = req.downloadHandler.text;
                if (!string.IsNullOrEmpty(body))
                    DataBroker.Instance?.OnIncomingDataReceived(body);

                // Start polling loop
                _pollCoroutine = StartCoroutine(PollLoop());
            }
            else
            {
                string err = $"[{_protocol}] {req.error} (HTTP {req.responseCode})";
                Debug.LogWarning(err);
                DataBroker.Instance?.NotifyConnectFailed(err);
            }
        }
    }

    private IEnumerator PollLoop()
    {
        while (true)
        {
            yield return new WaitForSeconds(pollingIntervalSeconds);

            using (var req = BuildGetRequest(_uri))
            {
                req.timeout = Mathf.RoundToInt(httpTimeoutSeconds);
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                {
                    string body = req.downloadHandler.text;
                    if (!string.IsNullOrEmpty(body))
                        DataBroker.Instance?.OnIncomingDataReceived(body);
                }
                else
                {
                    Debug.LogWarning($"[{_protocol}] Poll failed: {req.error}");
                    // Non-fatal: keep polling; persistent failures bubble up
                    // through DataBroker's timeout / disconnect path in the future
                }
            }
        }
    }

    private UnityWebRequest BuildGetRequest(string url)
    {
        var req = UnityWebRequest.Get(url);

        if (!string.IsNullOrEmpty(_apiKey))
            req.SetRequestHeader("Authorization", "Bearer " + _apiKey);

        req.SetRequestHeader("Accept", "application/json");

        if (allowSelfSignedCerts)
            req.certificateHandler = new AcceptAllCertificates();

        return req;
    }

    // ── WebSocket ─────────────────────────────────────────────

    private IEnumerator ConnectWebSocket()
    {
        _wsCts = new CancellationTokenSource();
        _ws    = new ClientWebSocket();

        // Inject API key as a query param on the WS handshake URL
        string wsUri = _uri;
        if (!string.IsNullOrEmpty(_apiKey))
            wsUri += (wsUri.Contains("?") ? "&" : "?") + "api_key=" + Uri.EscapeDataString(_apiKey);

        var connectTask = _ws.ConnectAsync(new Uri(wsUri), _wsCts.Token);

        float elapsed = 0f;
        while (!connectTask.IsCompleted)
        {
            elapsed += Time.deltaTime;
            if (elapsed >= wsConnectTimeoutSeconds)
            {
                _wsCts.Cancel();
                string tout = $"[{_protocol}] Connection timed out after {wsConnectTimeoutSeconds}s";
                Debug.LogWarning(tout);
                DataBroker.Instance?.NotifyConnectFailed(tout);
                yield break;
            }
            yield return null;
        }

        if (connectTask.IsFaulted || _ws.State != WebSocketState.Open)
        {
            string err = connectTask.Exception?.GetBaseException().Message ?? "Unknown error";
            string msg = $"[{_protocol}] {err}";
            Debug.LogWarning(msg);
            DataBroker.Instance?.NotifyConnectFailed(msg);
            yield break;
        }

        Debug.Log($"[{_protocol}] WebSocket open.");
        DataBroker.Instance?.NotifyConnectSucceeded();

        // Start background receive loop (off main thread)
        _ = ReceiveLoopAsync(_wsCts.Token);

        // Start heartbeat on main thread
        _heartbeatCoroutine = StartCoroutine(HeartbeatLoop());
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        var    sb     = new StringBuilder();

        try
        {
            while (_ws != null && _ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                sb.Clear();
                WebSocketReceiveResult result;

                do
                {
                    result = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        lock (_wsLock) _wsDisconnectedSignal = true;
                        return;
                    }

                    sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                }
                while (!result.EndOfMessage);

                string msg = sb.ToString();
                if (!string.IsNullOrEmpty(msg))
                    lock (_wsLock) _wsMessageQueue.Enqueue(msg);
            }
        }
        catch (OperationCanceledException) { /* normal shutdown */ }
        catch (Exception ex)
        {
            Debug.LogWarning($"[{_protocol}] Receive error: {ex.Message}");
            lock (_wsLock) _wsDisconnectedSignal = true;
        }
    }

    private IEnumerator HeartbeatLoop()
    {
        byte[] ping = Encoding.UTF8.GetBytes("{\"type\":\"ping\"}");

        while (_ws != null && _ws.State == WebSocketState.Open)
        {
            yield return new WaitForSeconds(heartbeatIntervalSeconds);

            if (_ws == null || _ws.State != WebSocketState.Open) break;

            var sendTask = _ws.SendAsync(
                new ArraySegment<byte>(ping),
                WebSocketMessageType.Text,
                true,
                _wsCts?.Token ?? CancellationToken.None);

            yield return new WaitUntil(() => sendTask.IsCompleted);

            if (sendTask.IsFaulted)
            {
                Debug.LogWarning($"[{_protocol}] Heartbeat send failed: " +
                                 sendTask.Exception?.GetBaseException().Message);
                HandleWsDisconnect();
                yield break;
            }
        }
    }

    private void HandleWsDisconnect()
    {
        if (_heartbeatCoroutine != null)
        {
            StopCoroutine(_heartbeatCoroutine);
            _heartbeatCoroutine = null;
        }

        _ws?.Dispose();
        _ws = null;
        _wsCts?.Dispose();
        _wsCts = null;

        Debug.LogWarning($"[{_protocol}] WebSocket disconnected.");
        DataBroker.Instance?.HandleDisconnect();
    }

    // ── Self-signed cert bypass (HTTP only) ───────────────────
    private class AcceptAllCertificates : CertificateHandler
    {
        protected override bool ValidateCertificate(byte[] certificateData) => true;
    }
}
