using UnityEngine;

public class OnlineServicesInitializer : MonoBehaviour
{
    [SerializeField] bool autoCreateManagers = true;
    [SerializeField] bool enableDebugConsole = true;
    
    private async void Start()
    {
        // Inicializar Unity Services después de crear los managers
        await LobbyManager.Instance.InitializeUnityServices();
    }

    void Awake()
    {
        if (!autoCreateManagers) return;
        
        // Create necessary managers here
        if (RelayManager.Instance == null)
        {
            var relayManager = new GameObject("RelayManager").AddComponent<RelayManager>();
            DontDestroyOnLoad(relayManager.gameObject);

            Debug.Log("[OnlineServicesInitializer] RelayManager creado automáticamente.");
        }

        if (LobbyManager.Instance == null)
        {
            var lobbyManager = new GameObject("LobbyManager").AddComponent<LobbyManager>();
            DontDestroyOnLoad(lobbyManager.gameObject);         

            Debug.Log("[OnlineServicesInitializer] LobbyManager creado automáticamente.");
        }

        if (enableDebugConsole && FindAnyObjectByType<DebugConsole>() == null)
        {
            var debugConsole = new GameObject("DebugConsole").AddComponent<DebugConsole>();
            DontDestroyOnLoad(debugConsole.gameObject);

            Debug.Log("[OnlineServicesInitializer] DebugConsole creado automáticamente.");
        }
        
    }
}
