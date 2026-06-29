using UnityEngine;

// Station3DVisual (UPGRADED)
// Drives the glow orbs above machines and workers,
// and routes clicks to the new VisualOverhaul panels.
public class Station3DVisual : MonoBehaviour
{
    public Renderer bottleneckIndicator;
    public Renderer workerStatusIndicator;

    [HideInInspector] public int stationIndex = -1;
    [HideInInspector] public FactoryManager factoryManager;
    [HideInInspector] public VisualOverhaul visualOverhaul;

    static readonly Color NormalGreen = new Color(0.15f, 0.90f, 0.45f);
    static readonly Color WarnAmber   = new Color(1.00f, 0.72f, 0.10f);
    static readonly Color DangerRed   = new Color(1.00f, 0.18f, 0.18f);
    static readonly Color PanicPurple = new Color(0.70f, 0.30f, 1.00f);
    static readonly Color CalmGray    = new Color(0.55f, 0.55f, 0.60f);

    private float _pulseT;
    private Color _currentBnColor = new Color(0.15f, 0.90f, 0.45f);
    private Color _currentWkColor = new Color(0.15f, 0.90f, 0.45f);
    private bool _isBottleneck;

    void Update()
    {
        _pulseT += Time.deltaTime;

        // Pulse the bottleneck orb
        if (bottleneckIndicator != null)
        {
            float pulse = _isBottleneck
                ? 0.6f + Mathf.Abs(Mathf.Sin(_pulseT * 3.5f)) * 0.4f   // fast intense pulse
                : 0.80f + Mathf.Sin(_pulseT * 1.2f) * 0.20f;            // gentle breathe
            var c = _currentBnColor;
            c.r *= pulse; c.g *= pulse; c.b *= pulse;
            bottleneckIndicator.material.color = c;
        }

        // Click detection
        if (factoryManager == null) return;
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;

        Camera cam = Camera.main;
        if (cam == null || !cam.enabled)
        {
            cam = null;
            foreach (var c in Camera.allCameras)
                if (c.enabled) { cam = c; break; }
        }
        if (cam == null) return;

        Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        if (Physics.Raycast(ray, out RaycastHit hit, 500f))
        {
            var visual = hit.collider.GetComponentInParent<Station3DVisual>();
            if (visual != this) return;

            // Determine what was clicked: machine or worker?
            bool clickedWorker = workerStatusIndicator != null &&
                (hit.collider.gameObject == workerStatusIndicator.gameObject ||
                 hit.collider.transform.IsChildOf(workerStatusIndicator.transform) ||
                 hit.collider.gameObject.name.ToLower().Contains("worker"));

            if (visualOverhaul != null)
            {
                if (clickedWorker)
                    visualOverhaul.OpenWorkerPanel(stationIndex);
                else
                    visualOverhaul.OpenMachinePanel(stationIndex);
            }
            else
            {
                // Fallback to old popup
                factoryManager.OpenStationPopup(stationIndex);
            }
        }
    }

    public void SetBottleneckState(bool isLineBottleneck, float relativeSlowness)
    {
        _isBottleneck = isLineBottleneck;
        _currentBnColor = isLineBottleneck
            ? DangerRed
            : Color.Lerp(NormalGreen, WarnAmber, Mathf.Clamp01(relativeSlowness));
    }

    public void SetWorkerStatus(string anomalyClass, float prob)
    {
        if (workerStatusIndicator == null) return;
        Color c;
        if (string.IsNullOrEmpty(anomalyClass) || anomalyClass == "Normal") c = NormalGreen;
        else if (anomalyClass.Contains("Cardiac") || anomalyClass.Contains("Down")) c = DangerRed;
        else if (anomalyClass.Contains("Exhaust")) c = WarnAmber;
        else if (anomalyClass.Contains("Panic"))   c = PanicPurple;
        else if (anomalyClass.Contains("Inactive")) c = CalmGray;
        else c = WarnAmber;
        _currentWkColor = c;

        // Pulse worker orb
        float pulse = (anomalyClass != "Normal" && !string.IsNullOrEmpty(anomalyClass))
            ? 0.7f + Mathf.Abs(Mathf.Sin(_pulseT * 2.5f)) * 0.3f
            : 0.85f + Mathf.Sin(_pulseT * 1.0f) * 0.15f;
        var fc = c;
        fc.r *= pulse; fc.g *= pulse; fc.b *= pulse;
        workerStatusIndicator.material.color = fc;
    }
}
