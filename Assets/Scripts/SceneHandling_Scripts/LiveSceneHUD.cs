using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using System.Collections;
using TMPro;

/// <summary>
/// Always-visible HUD overlay for Live_scene.
/// Responsibilities:
///   - Show the red disconnect banner while offline, flip it green and
///     show a brief "Reconnected" message once the auto-reconnect succeeds
///   - Back button (UI click or Escape key) - cleanly disconnects MQTT and
///     cancels any in-flight reconnect attempt, then returns to main menu
///   - Notifications container (wired up in Step 6)
/// </summary>
public class LiveSceneHUD : MonoBehaviour
{
    [Header("Disconnect Warning")]
    [SerializeField] private GameObject panelDisconnectWarning;
    [SerializeField] private TMP_Text   txtWarning;

    [Header("Notifications (reserved - Step 6)")]
    [SerializeField] private Transform  notificationsContainer;

    private Image     _warningImage;
    private Coroutine _reconnectedHideCoroutine;

    private static readonly Color RedWarningColor   = new Color(0.75f, 0.10f, 0.10f, 0.92f);
    private static readonly Color GreenSuccessColor = new Color(0.10f, 0.55f, 0.20f, 0.92f);
    private const float RECONNECTED_DISPLAY_SECONDS = 3f;

    // ── Lifecycle ─────────────────────────────────────────────

    private void Awake()
    {
        if (panelDisconnectWarning != null)
            _warningImage = panelDisconnectWarning.GetComponent<Image>();
    }

    private void Start()
    {
        // Ensure the warning is always hidden on scene entry regardless of
        // whatever active state the panel was saved with in the Editor.
        ForceHideImmediate();
    }

    private void OnEnable()
    {
        DataBroker.OnConnectionLost   += ShowDisconnectWarning;
        DataBroker.OnConnectSucceeded += ShowReconnectedThenHide;
    }

    private void OnDisable()
    {
        DataBroker.OnConnectionLost   -= ShowDisconnectWarning;
        DataBroker.OnConnectSucceeded -= ShowReconnectedThenHide;
    }

    private void Update()
    {
        // Escape key acts as a back button - same as clicking Btn_Back.
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            OnClickBack();
    }

    // ── Disconnect / reconnect banner ─────────────────────────

    // Shown immediately when DataBroker.OnConnectionLost fires. Stays red
    // and visible for as long as the connection is down - DataBroker's
    // auto-reconnect loop is what eventually clears this, by either
    // succeeding (-> green flash) or the user backing out manually.
    private void ShowDisconnectWarning()
    {
        if (_reconnectedHideCoroutine != null)
        {
            StopCoroutine(_reconnectedHideCoroutine);
            _reconnectedHideCoroutine = null;
        }

        if (panelDisconnectWarning != null)
            panelDisconnectWarning.SetActive(true);

        if (_warningImage != null)
            _warningImage.color = RedWarningColor;

        if (txtWarning != null)
            txtWarning.text = "[!] Connection lost - attempting to reconnect...";

        Debug.LogWarning("[HUD] Disconnect warning shown - red.");
    }

    // Shown when DataBroker.OnConnectSucceeded fires. In Live_scene this
    // only ever fires as a result of the reconnect loop (the very first
    // connect happens back in the main menu, before this HUD exists), so
    // every call here genuinely means "we just got back online."
    private void ShowReconnectedThenHide()
    {
        if (panelDisconnectWarning != null)
            panelDisconnectWarning.SetActive(true);

        if (_warningImage != null)
            _warningImage.color = GreenSuccessColor;

        if (txtWarning != null)
            txtWarning.text = "[OK] Reconnected";

        Debug.Log("[HUD] Reconnected - showing green confirmation.");

        if (_reconnectedHideCoroutine != null)
            StopCoroutine(_reconnectedHideCoroutine);
        _reconnectedHideCoroutine = StartCoroutine(HideAfterDelay(RECONNECTED_DISPLAY_SECONDS));
    }

    private IEnumerator HideAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        ForceHideImmediate();
        _reconnectedHideCoroutine = null;
    }

    private void ForceHideImmediate()
    {
        if (panelDisconnectWarning != null)
            panelDisconnectWarning.SetActive(false);
    }

    // ── Back / Escape ─────────────────────────────────────────

public void OnClickBack()
    {
        DataBroker.Instance?.CancelReconnect();

        // Disconnect whichever transport is active
        ConnectionMode mode = AppStateManager.Instance != null
            ? AppStateManager.Instance.CurrentMode
            : ConnectionMode.Demo;

        if (mode == ConnectionMode.MQTT)
            MqttMachineReceiver.Instance?.Disconnect();
        else if (mode == ConnectionMode.HTTPS_WS)
            HttpsConnectionManager.Instance?.Disconnect();
        // Local and Demo have no persistent connection to tear down

        if (AppStateManager.Instance != null)
            AppStateManager.Instance.IsConnected = false;

        SceneManager.LoadScene("Scene_MainMenu");
    }

    // ── Dashboard switch (right-side button in Live_scene) ────

public void OnClickSwitchToDashboard()
    {
        const string sceneName = "Scene_DashBoard";
        bool found = false;
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCountInBuildSettings; i++)
        {
            string path = UnityEngine.SceneManagement.SceneUtility.GetScenePathByBuildIndex(i);
            if (System.IO.Path.GetFileNameWithoutExtension(path) == sceneName)
            { found = true; break; }
        }
        if (!found)
        {
            NotificationManager.Notify("Dashboard scene not in Build Settings yet.", NotificationKind.Warning);
            return;
        }
        SceneManager.LoadScene(sceneName);
    }
}
