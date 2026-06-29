using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Handles navigation buttons in Scene_DashBoard.
/// Btn_Back          -> returns to Scene_MainMenu (full disconnect)
/// Btn_switchLiveScene -> switches to Live_scene (keeps connection alive)
/// </summary>
public class DashboardSceneController : MonoBehaviour
{
    public void OnClickBack()
    {
        // Full disconnect - user is done with the session
        DataBroker.Instance?.CancelReconnect();

        if (AppStateManager.Instance != null)
        {
            var mode = AppStateManager.Instance.CurrentMode;
            if (mode == ConnectionMode.MQTT)
                MqttMachineReceiver.Instance?.Disconnect();
            else if (mode == ConnectionMode.HTTPS_WS)
                HttpsConnectionManager.Instance?.Disconnect();

            AppStateManager.Instance.IsConnected = false;
        }

        SceneManager.LoadScene("Scene_MainMenu");
    }

    public void OnClickSwitchToLiveScene()
    {
        // Keep connection alive - just swap view
        SceneManager.LoadScene("Live_scene");
    }
}
