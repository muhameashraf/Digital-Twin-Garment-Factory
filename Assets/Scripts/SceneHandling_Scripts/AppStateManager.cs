using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Possible connection modes the user can pick from Panel_ModeSelection.
/// MQTT     - direct MQTT broker (M2MqttUnity)
/// HTTPS_WS - HTTP REST or WebSocket endpoint
/// Local    - local file/database dataset
/// Demo     - pre-loaded demo data, no real connection needed
/// </summary>
public enum ConnectionMode { MQTT, HTTPS_WS, Local, Demo }

public class AppStateManager : MonoBehaviour
{
    public static AppStateManager Instance { get; private set; }

    public ConnectionMode CurrentMode { get; set; } = ConnectionMode.Demo;
    public bool IsConnected           { get; set; } = false;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            // Boot from Scene_Bootstrapper into the Main Menu
            SceneManager.LoadScene("Scene_MainMenu");
        }
        else
        {
            Destroy(gameObject);
        }
    }
}
