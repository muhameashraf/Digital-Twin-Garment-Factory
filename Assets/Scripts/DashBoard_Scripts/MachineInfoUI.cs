using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class MachineInfoUI : MonoBehaviour
{
    [Header("Header Fields")]
    public TextMeshProUGUI txt_StationName;

    [Header("Row Text Fields (Labels & Values)")]
    public TextMeshProUGUI txt_IDValue;
    public TextMeshProUGUI txt_WorkerValue;
    public TextMeshProUGUI txt_OperationTypeValue;
    public TextMeshProUGUI txt_StyleValue;
    public TextMeshProUGUI txt_TotalFinishedValue;
    public TextMeshProUGUI txt_WipValue;
    public TextMeshProUGUI txt_EfficiencyValue;
    public TextMeshProUGUI txt_StatusValue;

    [Header("UI Elements & Backgrounds")]
    public Image panelBg;
    public Image headerBar;
    public Image statusDot;
    public Image divider;
    [Tooltip("Drag the Image component of 'Row_Status' here to change its background color dynamically.")]
    public Image img_StatusRowBg; 
    public Button closeButton;

    [Header("AI Indicators")]
    [Tooltip("Image whose fill (anchorMax.x) shows predicted efficiency 0-100%.")]
    public Image efficiencyBar;
    [Tooltip("Small colored dot/panel: green=OK, yellow=watch, red=bottleneck.")]
    public Image bottleneckIndicator;

    [Header("Spawn Settings")]
    [SerializeField] private Vector3 heightOffset = new Vector3(0f, 1.8f, 0f); 

    // ── Design Tokens ─────────────────────────────────────────
    static readonly Color BG_COLOR     = new Color(0.043f, 0.082f, 0.125f, 0.95f); 
    static readonly Color HEADER_COLOR = new Color(0.067f, 0.133f, 0.196f, 1.00f); 
    static readonly Color ACCENT       = new Color(0.000f, 0.761f, 1.000f, 1.00f); // #00C2FF
    static readonly Color TEXT_COLOR   = new Color(0.878f, 0.941f, 1.000f, 1.00f); // #E0F0FF
    static readonly Color STATUS_TEXT_COLOR = Color.white;

    // Background State Colors
    static readonly Color COL_RUNNING  = new Color(0.000f, 0.565f, 0.290f, 1.00f);
    static readonly Color COL_IDLE     = new Color(0.650f, 0.520f, 0.000f, 1.00f);
    static readonly Color COL_FAULT    = new Color(0.690f, 0.050f, 0.160f, 1.00f);
    // ─────────────────────────────────────────────────────────

    void Awake()
    {
        ApplyDesign();
        if (closeButton != null)
            closeButton.onClick.AddListener(Hide);
        gameObject.SetActive(false);
    }

    void ApplyDesign()
    {
        if (panelBg   != null) panelBg.color  = BG_COLOR;
        if (headerBar != null) headerBar.color = HEADER_COLOR;
        if (divider   != null) divider.color   = ACCENT;

        if (txt_StationName != null)
        {
            txt_StationName.color     = ACCENT;
            txt_StationName.fontSize  = 22;
            txt_StationName.fontStyle = FontStyles.Bold;
            txt_StationName.alignment = TextAlignmentOptions.MidlineLeft;
        }

        TextMeshProUGUI[] valueFields = { 
            txt_IDValue, txt_WorkerValue, txt_OperationTypeValue, 
            txt_StyleValue, txt_TotalFinishedValue, txt_WipValue, 
            txt_EfficiencyValue 
        };
        foreach (var t in valueFields)
        {
            if (t == null) continue;
            t.color    = TEXT_COLOR;
            t.fontSize = 16;
        }

        if (txt_StatusValue != null)
        {
            txt_StatusValue.color     = STATUS_TEXT_COLOR;
            txt_StatusValue.fontSize  = 16;
            txt_StatusValue.fontStyle = FontStyles.Bold;
        }
    }

    public void Show(MachineData data, Transform machineTransform)
    {
        HandleBillboard();
        if (txt_StationName        != null) txt_StationName.text        = data.StationName;
        if (txt_IDValue            != null) txt_IDValue.text            = data.StationID;
        if (txt_WorkerValue        != null) txt_WorkerValue.text        = data.WorkerName;
        if (txt_OperationTypeValue != null) txt_OperationTypeValue.text = data.OperationType;
        if (txt_StyleValue         != null) txt_StyleValue.text         = data.Style;
        RefreshLiveMetrics(data);
        gameObject.SetActive(true);
    }

    private void LateUpdate()
    {
        if (gameObject.activeSelf)
            HandleBillboard();
    }

    private void HandleBillboard()
    {
        if (Camera.main != null)
        {
            transform.LookAt(Camera.main.transform);
            transform.Rotate(0f, 180f, 0f);
        }
    }

    public void Hide()
    {
        gameObject.SetActive(false);
    }

    Color GetStatusColor(string status)
    {
        if (status == "Running") return COL_RUNNING;
        if (status == "Idle")    return COL_IDLE;
        if (status == "Fault")   return COL_FAULT;
        return Color.gray;
    }

    private void RefreshLiveMetrics(MachineData data)
    {
        if (txt_TotalFinishedValue != null) txt_TotalFinishedValue.text = data.TotalFinished.ToString();
        if (txt_WipValue           != null) txt_WipValue.text           = data.WIP.ToString();
        if (txt_EfficiencyValue    != null) txt_EfficiencyValue.text    = data.Efficiency.ToString("F1") + "%";

        Color stateColor = GetStatusColor(data.status);
        if (txt_StatusValue != null) txt_StatusValue.text  = data.status;
        if (img_StatusRowBg != null) img_StatusRowBg.color = stateColor;
        if (statusDot       != null) statusDot.color       = stateColor;

        if (efficiencyBar != null)
        {
            float t = Mathf.Clamp01(data.Efficiency / 100f);
            var rt = efficiencyBar.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = new Vector2(t, 1f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            efficiencyBar.color = Color.Lerp(
                new Color(0.8f, 0.1f, 0.1f),
                new Color(0.0f, 0.76f, 1.0f),
                t);
        }

        if (bottleneckIndicator != null)
        {
            float bp = GetBottleneckProb(data.StationID);
            if      (bp >= 0.6f) bottleneckIndicator.color = new Color(0.85f, 0.15f, 0.15f);
            else if (bp >= 0.3f) bottleneckIndicator.color = new Color(0.90f, 0.70f, 0.10f);
            else                 bottleneckIndicator.color = new Color(0.10f, 0.80f, 0.30f);
        }
    }

    private static float GetBottleneckProb(string stationID)
    {
        if (SimulationManager.Instance == null) return 0f;
        var probs = SimulationManager.Instance.LastBottleneckProbs;
        if (probs == null) return 0f;
        int idx = ParseStationIndex(stationID);
        return (idx >= 0 && idx < probs.Length) ? probs[idx] : 0f;
    }

    private static int ParseStationIndex(string stationID)
    {
        if (string.IsNullOrEmpty(stationID)) return -1;
        var parts = stationID.Split('-');
        if (parts.Length >= 2 && int.TryParse(parts[1], out int num))
            return num - 1;
        return -1;
    }

    public void UpdateData(MachineData data)
    {
        if (!gameObject.activeSelf) return;
        if (txt_WorkerValue != null) txt_WorkerValue.text = data.WorkerName;
        RefreshLiveMetrics(data);
    }
}
