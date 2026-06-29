using UnityEngine;
using System;
using System.Collections;
using System.Data;
using System.IO;
using System.Text;
using Mono.Data.Sqlite;

/// <summary>
/// Manages a local SQLite database as a data source for the monitoring system.
///
/// CONNECT flow:
///   1. Validates the file path exists and is a valid SQLite file.
///   2. Opens the connection (with optional password via SQLCipher if provided).
///   3. Reads or creates the expected schema (station_data table).
///   4. Fires DataBroker.NotifyConnectSucceeded() and starts a polling loop.
///
/// POLL loop:
///   Every <pollIntervalSeconds> seconds:
///   - Queries the latest row per station from station_data.
///   - Serialises the result to JSON and forwards to DataBroker.OnIncomingDataReceived().
///
/// SCHEMA expected (auto-created if missing):
///   CREATE TABLE station_data (
///       id            INTEGER PRIMARY KEY AUTOINCREMENT,
///       station_id    TEXT    NOT NULL,          -- e.g. "ST-01"
///       timestamp     TEXT    NOT NULL,          -- ISO-8601 UTC
///       operation_type TEXT,
///       style         TEXT,
///       total_finished INTEGER DEFAULT 0,
///       wip           INTEGER DEFAULT 0,
///       efficiency    REAL    DEFAULT 0.0,
///       status        TEXT    DEFAULT 'Idle'     -- Running|Idle|Fault
///   );
///
/// JSON output format (one object per station, array at top level):
///   [
///     { "stationId":"ST-01", "operationType":"...", "style":"...",
///       "totalFinished":24, "wip":4, "efficiency":91.2, "status":"Running",
///       "timestamp":"2025-01-01T12:00:00Z" },
///     ...
///   ]
///
/// Threading: DB reads run on a background thread via System.Threading.Tasks.Task
/// to avoid blocking Unity's main thread. Results are marshalled back via a queue.
/// </summary>
public class LocalDatabaseManager : MonoBehaviour
{
    // ── Singleton ─────────────────────────────────────────────
    public static LocalDatabaseManager Instance { get; private set; }

    // ── Inspector ─────────────────────────────────────────────
    [Header("Polling")]
    [Tooltip("Seconds between database reads once connected.")]
    [SerializeField] private float pollIntervalSeconds = 2f;

    [Tooltip("Seconds to wait for a DB operation before considering it timed out.")]
    [SerializeField] private float dbTimeoutSeconds = 10f;

    // ── Runtime state ─────────────────────────────────────────
    private string    _dbPath;
    private string    _password;
    private SqliteConnection _connection;
    private Coroutine _pollCoroutine;
    private bool      _connected;

    // Background-to-main-thread queue
    private readonly System.Collections.Generic.Queue<string> _resultQueue
        = new System.Collections.Generic.Queue<string>();
    private readonly object _queueLock = new object();

    private string _pendingError;   // set on background thread, read on main thread
    private bool   _connectSucceeded;

    // ── Lifecycle ─────────────────────────────────────────────

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void Update()
    {
        // Handle connect result signalled from background thread
        if (_connectSucceeded)
        {
            _connectSucceeded = false;
            DataBroker.Instance?.NotifyConnectSucceeded();
            _pollCoroutine = StartCoroutine(PollLoop());
        }

        if (_pendingError != null)
        {
            string err = _pendingError;
            _pendingError = null;
            DataBroker.Instance?.NotifyConnectFailed(err);
        }

        // Drain incoming DB rows
        lock (_queueLock)
        {
            while (_resultQueue.Count > 0)
            {
                string json = _resultQueue.Dequeue();
                DataBroker.Instance?.OnIncomingDataReceived(json);
            }
        }
    }

    private void OnDestroy()
    {
        Disconnect();
    }

    // ── Public API ────────────────────────────────────────────

    /// <summary>
    /// Opens the SQLite database at <paramref name="path"/>.
    /// If <paramref name="password"/> is non-empty, SQLCipher encryption is used.
    /// </summary>
    public void Connect(string path, string password)
    {
        _dbPath   = path;
        _password = password;

        // Basic path validation on main thread (fast)
        if (string.IsNullOrWhiteSpace(path))
        {
            DataBroker.Instance?.NotifyConnectFailed("[LocalDB] Path cannot be empty.");
            return;
        }

        // Expand special tokens
        if (path.StartsWith("%PersistentData%"))
            path = path.Replace("%PersistentData%", Application.persistentDataPath);
        else if (path.StartsWith("%StreamingAssets%"))
            path = path.Replace("%StreamingAssets%", Application.streamingAssetsPath);

        _dbPath = path;

        if (!File.Exists(path))
        {
            DataBroker.Instance?.NotifyConnectFailed(
                $"[LocalDB] File not found: {path}\n" +
                "Tip: use %PersistentData%/factory.db to create in the app data folder.");
            return;
        }

        // Heavy work off main thread
        System.Threading.Tasks.Task.Run(() => ConnectBackground());
    }

    public void Disconnect()
    {
        _connected = false;

        if (_pollCoroutine != null)
        {
            StopCoroutine(_pollCoroutine);
            _pollCoroutine = null;
        }

        try { _connection?.Close(); } catch { }
        _connection?.Dispose();
        _connection = null;

        Debug.Log("[LocalDB] Disconnected.");
        _dbPath = _password = null;
    }

    // ── Background connect ────────────────────────────────────

    private void ConnectBackground()
    {
        try
        {
            // Validate magic bytes (SQLite files start with "SQLite format 3\0")
            if (!IsSqliteFile(_dbPath))
            {
                _pendingError = $"[LocalDB] '{_dbPath}' is not a valid SQLite database file.";
                return;
            }

            string connStr = BuildConnectionString(_dbPath, _password);
            _connection = new SqliteConnection(connStr);
            _connection.Open();

            // Ensure schema exists
            EnsureSchema();

            _connected = true;
            _connectSucceeded = true;  // picked up by Update()

            Debug.Log($"[LocalDB] Connected to: {_dbPath}");
        }
        catch (Exception ex)
        {
            _pendingError = $"[LocalDB] {ex.Message}";
            Debug.LogError($"[LocalDB] Connect failed: {ex}");
        }
    }

    private string BuildConnectionString(string path, string password)
    {
        var sb = new StringBuilder();
        sb.Append($"Data Source={path};Version=3;");

        if (!string.IsNullOrEmpty(password))
            sb.Append($"Password={password};");

        sb.Append($"Connection Timeout={Mathf.RoundToInt(dbTimeoutSeconds)};");
        return sb.ToString();
    }

    private static bool IsSqliteFile(string path)
    {
        try
        {
            byte[] header = new byte[16];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                fs.Read(header, 0, 16);

            string magic = Encoding.ASCII.GetString(header);
            return magic.StartsWith("SQLite format 3");
        }
        catch { return false; }
    }

    private void EnsureSchema()
    {
        const string createTable = @"
            CREATE TABLE IF NOT EXISTS station_data (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                station_id     TEXT    NOT NULL,
                timestamp      TEXT    NOT NULL,
                operation_type TEXT,
                style          TEXT,
                total_finished INTEGER DEFAULT 0,
                wip            INTEGER DEFAULT 0,
                efficiency     REAL    DEFAULT 0.0,
                status         TEXT    DEFAULT 'Idle'
            );
            CREATE INDEX IF NOT EXISTS idx_station_ts ON station_data (station_id, timestamp DESC);
        ";

        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = createTable;
            cmd.ExecuteNonQuery();
        }

        Debug.Log("[LocalDB] Schema verified / created.");
    }

    // ── Poll loop ─────────────────────────────────────────────

    private IEnumerator PollLoop()
    {
        while (_connected)
        {
            yield return new WaitForSeconds(pollIntervalSeconds);
            if (!_connected) yield break;

            // Read off main thread
            bool done = false;
            System.Threading.Tasks.Task.Run(() =>
            {
                ReadLatestRows();
                done = true;
            });

            yield return new WaitUntil(() => done);
        }
    }

    private void ReadLatestRows()
    {
        if (_connection == null || _connection.State != ConnectionState.Open) return;

        try
        {
            // Select the most recent row per station_id
            const string sql = @"
                SELECT sd.station_id, sd.timestamp, sd.operation_type,
                       sd.style, sd.total_finished, sd.wip, sd.efficiency, sd.status
                FROM   station_data sd
                INNER JOIN (
                    SELECT station_id, MAX(timestamp) AS latest
                    FROM   station_data
                    GROUP  BY station_id
                ) latest ON sd.station_id = latest.station_id
                        AND sd.timestamp  = latest.latest
                ORDER  BY sd.station_id;
            ";

            var sb = new StringBuilder("[");
            bool first = true;

            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText = sql;
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        if (!first) sb.Append(",");
                        first = false;

                        string stationId     = SafeString(reader, 0);
                        string timestamp     = SafeString(reader, 1);
                        string operationType = SafeString(reader, 2);
                        string style         = SafeString(reader, 3);
                        int    totalFinished = SafeInt(reader, 4);
                        int    wip           = SafeInt(reader, 5);
                        float  efficiency    = SafeFloat(reader, 6);
                        string status        = SafeString(reader, 7);

                        sb.Append("{");
                        sb.Append($"\"stationId\":\"{Escape(stationId)}\",");
                        sb.Append($"\"operationType\":\"{Escape(operationType)}\",");
                        sb.Append($"\"style\":\"{Escape(style)}\",");
                        sb.Append($"\"totalFinished\":{totalFinished},");
                        sb.Append($"\"wip\":{wip},");
                        sb.Append($"\"efficiency\":{efficiency:F2},");
                        sb.Append($"\"status\":\"{Escape(status)}\",");
                        sb.Append($"\"timestamp\":\"{Escape(timestamp)}\"");
                        sb.Append("}");
                    }
                }
            }

            sb.Append("]");
            string json = sb.ToString();

            // Only forward if there is actual data
            if (!first)
                lock (_queueLock) _resultQueue.Enqueue(json);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LocalDB] Read error: {ex.Message}");
        }
    }

    // ── Helper utilities ──────────────────────────────────────

    private static string SafeString(IDataReader r, int col)
        => r.IsDBNull(col) ? "" : r.GetString(col);

    private static int SafeInt(IDataReader r, int col)
        => r.IsDBNull(col) ? 0 : r.GetInt32(col);

    private static float SafeFloat(IDataReader r, int col)
        => r.IsDBNull(col) ? 0f : Convert.ToSingle(r.GetValue(col));

    /// <summary>Minimal JSON string escaping (backslash and double-quote only).</summary>
    private static string Escape(string s)
        => string.IsNullOrEmpty(s) ? "" : s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    // ── Optional: insert a row (for testing / demo seeding) ───

    /// <summary>
    /// Inserts one station snapshot into station_data.
    /// Useful for seeding demo data or from editor context menus.
    /// </summary>
    public void InsertRow(string stationId, string operationType, string style,
                          int totalFinished, int wip, float efficiency, string status)
    {
        if (_connection == null || _connection.State != ConnectionState.Open)
        {
            Debug.LogWarning("[LocalDB] InsertRow called but DB is not open.");
            return;
        }

        try
        {
            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText = @"
                    INSERT INTO station_data
                        (station_id, timestamp, operation_type, style,
                         total_finished, wip, efficiency, status)
                    VALUES
                        (@sid, @ts, @op, @style, @tf, @wip, @eff, @st);";

                cmd.Parameters.Add(new SqliteParameter("@sid",   stationId));
                cmd.Parameters.Add(new SqliteParameter("@ts",    DateTime.UtcNow.ToString("o")));
                cmd.Parameters.Add(new SqliteParameter("@op",    operationType));
                cmd.Parameters.Add(new SqliteParameter("@style", style));
                cmd.Parameters.Add(new SqliteParameter("@tf",    totalFinished));
                cmd.Parameters.Add(new SqliteParameter("@wip",   wip));
                cmd.Parameters.Add(new SqliteParameter("@eff",   efficiency));
                cmd.Parameters.Add(new SqliteParameter("@st",    status));

                cmd.ExecuteNonQuery();
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LocalDB] InsertRow failed: {ex.Message}");
        }
    }

    // ── Editor context menus ──────────────────────────────────

    [ContextMenu("Seed Demo Rows (6 stations)")]
    public void SeedDemoRows()
    {
        string[] ids  = { "ST-01","ST-02","ST-03","ST-04","ST-05","ST-06" };
        string[] ops  = { "Sleeve Attaching","Collar Stitching","Hemming",
                          "Button Hole","Ironing","Final QC" };
        string[] statuses = { "Running","Running","Idle","Running","Fault","Running" };
        float[]  effs = { 91.2f, 78.5f, 45.0f, 88.3f, 30.0f, 95.1f };

        for (int i = 0; i < ids.Length; i++)
            InsertRow(ids[i], ops[i], "Polo Shirt XL",
                      UnityEngine.Random.Range(10, 50),
                      UnityEngine.Random.Range(0, 8),
                      effs[i], statuses[i]);

        Debug.Log("[LocalDB] Demo rows seeded.");
    }
}
