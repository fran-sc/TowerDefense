using UnityEngine;

/// <summary>
/// Inicializa los sistemas necesarios para Relay y Lobby.
/// Debe existir en la escena ANTES de NetworkUI.
/// 
/// Puedes adjuntarlo al mismo GameObject que NetworkManager.
/// </summary>
public class OnlineServicesInitializer : MonoBehaviour
{
    [Header("Auto-crea los managers si no existen")]
    [SerializeField] private bool autoCreateManagers = true;

    [Header("Debug")]
    [SerializeField] private bool enableDebugConsole = true;



    private async void Start()
    {
        // Inicializar Unity Services después de crear los managers
        await LobbyManager.Instance.InitializeUnityServices();
    }
    private void Awake()
    {
        if (!autoCreateManagers) return;

        // Asegurar que RelayManager existe
        if (RelayManager.Instance == null)
        {
            var relayGO = new GameObject("RelayManager");
            relayGO.AddComponent<RelayManager>();
            DontDestroyOnLoad(relayGO);
            Debug.Log("[Init] RelayManager creado.");
        }

        // Asegurar que LobbyManager existe
        if (LobbyManager.Instance == null)
        {
            var lobbyGO = new GameObject("LobbyManager");
            lobbyGO.AddComponent<LobbyManager>();
            DontDestroyOnLoad(lobbyGO);
            Debug.Log("[Init] LobbyManager creado.");
        }

        // Crear consola de debug para builds
        if (enableDebugConsole && FindObjectOfType<DebugConsole>() == null)
        {
            var consoleGO = new GameObject("DebugConsole");
            consoleGO.AddComponent<DebugConsole>();
            DontDestroyOnLoad(consoleGO);
            Debug.Log("[Init] DebugConsole creado.");
        }
    }
}
