using System.Collections.Generic;
using Unity.Netcode;
using Unity.Services.Lobbies.Models;
using UnityEngine;

/// <summary>
/// UI de conexión con Lobby + Relay.
/// Permite crear/buscar lobbies y conectarse online sin IPs.
/// </summary>
public class NetworkUI : MonoBehaviour
{
    // Singleton para evitar duplicados
    private static NetworkUI instance;

    // Estados de la UI
    private enum UIState
    {
        Initializing,   // Esperando que Unity Services se inicialice
        MainMenu,       // Menú principal: Create/Join/QuickJoin
        CreatingLobby,  // Creando lobby (async)
        InLobby,        // Dentro de un lobby, esperando jugadores
        BrowsingLobbies,// Viendo lista de lobbies
        JoiningLobby,   // Uniéndose a un lobby (async)
        Connected       // Conectado y jugando
    }

    private UIState currentState = UIState.Initializing;
    private string statusMessage = "Inicializando...";
    private string lobbyCodeInput = "";
    private string playerNameInput = "Player";
    private Vector2 lobbyListScroll;
    private List<Lobby> lobbies = new List<Lobby>();

    private void Awake()
    {
        // Solo permitir una instancia
        if (instance != null && instance != this)
        {
            Debug.LogWarning("[NetworkUI] Ya existe una instancia - destruyendo duplicado.");
            Destroy(this);
            return;
        }
        instance = this;
    }

    private async void Start()
    {
        // Inicializar Unity Services al arrancar
        try
        {
            await LobbyManager.Instance.InitializeUnityServices();
            LobbyManager.Instance.PlayerName = playerNameInput;

            // Suscribirse al evento de juego iniciado (para clientes)
            LobbyManager.Instance.OnGameStarted += OnHostStartedGame;

            currentState = UIState.MainMenu;
            statusMessage = "";
        }
        catch (System.Exception e)
        {
            statusMessage = $"Error: {e.Message}";
        }
    }

    private void OnDestroy()
    {
        // Desuscribirse del evento
        if (LobbyManager.Instance != null)
        {
            LobbyManager.Instance.OnGameStarted -= OnHostStartedGame;
        }
    }

    /// <summary>
    /// Cuando el host inicia el juego, los clientes se conectan automáticamente.
    /// </summary>
    private void OnHostStartedGame()
    {
        if (LobbyManager.Instance.IsLobbyHost()) return; // El host no necesita esto

        Debug.Log("[NetworkUI] El host inició - conectando como cliente...");
        
        // Verificar que Relay está configurado
        if (!RelayManager.Instance.IsRelayConnected)
        {
            Debug.LogError("[NetworkUI] ERROR: Relay no está configurado! No se puede conectar.");
            statusMessage = "Error: Relay no configurado";
            return;
        }

        NetworkManager.Singleton.StartClient();
        currentState = UIState.Connected;
    }

    private GUIStyle boxStyle;
    private GUIStyle headerStyle;
    private bool stylesInitialized = false;

    private void InitStyles()
    {
        if (stylesInitialized) return;

        boxStyle = new GUIStyle(GUI.skin.box);
        boxStyle.normal.background = MakeTexture(2, 2, new Color(0.1f, 0.1f, 0.1f, 0.95f));

        headerStyle = new GUIStyle(GUI.skin.label);
        headerStyle.fontSize = 16;
        headerStyle.fontStyle = FontStyle.Bold;

        stylesInitialized = true;
    }

    private Texture2D MakeTexture(int width, int height, Color color)
    {
        Color[] pixels = new Color[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
        Texture2D tex = new Texture2D(width, height);
        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private void OnGUI()
    {
        if (NetworkManager.Singleton == null) return;

        InitStyles();

        // Si ya estamos conectados en red, mostrar estado
        if (NetworkManager.Singleton.IsClient || NetworkManager.Singleton.IsServer)
        {
            currentState = UIState.Connected;
        }

        switch (currentState)
        {
            case UIState.Initializing:
                DrawInitializing();
                break;
            case UIState.MainMenu:
                DrawMainMenu();
                break;
            case UIState.CreatingLobby:
            case UIState.JoiningLobby:
                DrawLoading();
                break;
            case UIState.InLobby:
                DrawInLobby();
                break;
            case UIState.BrowsingLobbies:
                DrawBrowseLobbies();
                break;
            case UIState.Connected:
                DrawConnectedStatus();
                break;
        }
    }

    private void DrawInitializing()
    {
        Rect area = new Rect(10, 10, 320, 80);
        GUI.Box(area, "", boxStyle);
        GUILayout.BeginArea(new Rect(area.x + 10, area.y + 10, area.width - 20, area.height - 20));
        GUILayout.Label("Inicializando Unity Services...", headerStyle);
        if (!string.IsNullOrEmpty(statusMessage))
            GUILayout.Label(statusMessage);
        GUILayout.EndArea();
    }

    private void DrawMainMenu()
    {
        Rect area = new Rect(10, 10, 320, 350);
        GUI.Box(area, "", boxStyle);
        GUILayout.BeginArea(new Rect(area.x + 10, area.y + 10, area.width - 20, area.height - 20));

        GUILayout.Label("MOBA Helicopter - Online", headerStyle);

        // Nombre del jugador
        GUILayout.Space(10);
        GUILayout.Label("Tu nombre:");
        playerNameInput = GUILayout.TextField(playerNameInput, 20);
        LobbyManager.Instance.PlayerName = playerNameInput;

        GUILayout.Space(15);

        // Botón QuickJoin (lo más simple)
        if (GUILayout.Button("Quick Play (Buscar o Crear)", GUILayout.Height(40)))
        {
            QuickJoinOrCreate();
        }

        GUILayout.Space(10);

        // Crear lobby
        if (GUILayout.Button("Crear Partida"))
        {
            CreateNewLobby();
        }

        // Buscar lobbies
        if (GUILayout.Button("Buscar Partidas"))
        {
            BrowseLobbies();
        }

        GUILayout.Space(10);

        // Unirse por código
        GUILayout.Label("Código del Lobby:");
        GUILayout.BeginHorizontal();
        
        // Campo de texto más grande y limpio
        GUI.SetNextControlName("LobbyCodeField");
        lobbyCodeInput = GUILayout.TextField(lobbyCodeInput, 8, GUILayout.Width(120), GUILayout.Height(25));
        
        // Botón Unirse
        if (GUILayout.Button("Unirse", GUILayout.Height(25)))
        {
            string code = lobbyCodeInput.Trim().ToUpper();
            Debug.Log($"[NetworkUI] Intentando unirse con código: '{code}' (longitud: {code.Length})");
            if (!string.IsNullOrEmpty(code))
            {
                JoinByCode(code);
            }
            else
            {
                statusMessage = "Ingresa un código válido";
            }
        }
        GUILayout.EndHorizontal();
        
        // Mostrar lo que se está escribiendo para debug
        if (!string.IsNullOrEmpty(lobbyCodeInput))
        {
            GUILayout.Label($"Código: {lobbyCodeInput.ToUpper()}", GUILayout.Height(15));
        }

        // Mensaje de estado
        if (!string.IsNullOrEmpty(statusMessage))
        {
            GUILayout.Space(10);
            GUILayout.Label(statusMessage);
        }

        GUILayout.EndArea();
    }

    private void DrawLoading()
    {
        Rect area = new Rect(10, 10, 320, 80);
        GUI.Box(area, "", boxStyle);
        GUILayout.BeginArea(new Rect(area.x + 10, area.y + 10, area.width - 20, area.height - 20));
        GUILayout.Label(statusMessage, headerStyle);
        GUILayout.EndArea();
    }

    private void DrawInLobby()
    {
        var lobby = LobbyManager.Instance.CurrentLobby;
        if (lobby == null)
        {
            currentState = UIState.MainMenu;
            return;
        }

        Rect area = new Rect(10, 10, 350, 320);
        GUI.Box(area, "", boxStyle);
        GUILayout.BeginArea(new Rect(area.x + 10, area.y + 10, area.width - 20, area.height - 20));

        GUILayout.Label($"Lobby: {lobby.Name}", headerStyle);
        GUILayout.Space(5);
        GUILayout.Label($"Código para unirse: {lobby.LobbyCode}");
        GUILayout.Label($"Jugadores: {lobby.Players.Count}/{lobby.MaxPlayers}");

        GUILayout.Space(10);
        GUILayout.Label("Jugadores en lobby:");
        foreach (var player in lobby.Players)
        {
            string name = player.Data != null && player.Data.ContainsKey("PlayerName")
                ? player.Data["PlayerName"].Value
                : "???";
            string hostTag = player.Id == lobby.HostId ? " [HOST]" : "";
            GUILayout.Label($"  - {name}{hostTag}");
        }

        GUILayout.Space(15);

        // Solo el host puede iniciar
        if (LobbyManager.Instance.IsLobbyHost())
        {
            if (GUILayout.Button("INICIAR PARTIDA", GUILayout.Height(40)))
            {
                StartGame();
            }
        }
        else
        {
            GUILayout.Label("Esperando a que el host inicie...");
        }

        GUILayout.Space(10);
        if (GUILayout.Button("Salir del Lobby"))
        {
            LeaveLobby();
        }

        GUILayout.EndArea();
    }

    private void DrawBrowseLobbies()
    {
        Rect area = new Rect(10, 10, 400, 380);
        GUI.Box(area, "", boxStyle);
        GUILayout.BeginArea(new Rect(area.x + 10, area.y + 10, area.width - 20, area.height - 20));

        GUILayout.Label("Partidas Disponibles", headerStyle);

        GUILayout.Space(5);
        if (GUILayout.Button("Refrescar"))
        {
            _ = RefreshLobbyList();
        }

        GUILayout.Space(10);

        if (lobbies.Count == 0)
        {
            GUILayout.Label("No hay partidas disponibles.");
        }
        else
        {
            lobbyListScroll = GUILayout.BeginScrollView(lobbyListScroll, GUILayout.Height(200));
            foreach (var lobby in lobbies)
            {
                GUILayout.BeginHorizontal("box");
                GUILayout.Label($"{lobby.Name} ({lobby.Players.Count}/{lobby.MaxPlayers})", GUILayout.Width(200));
                if (GUILayout.Button("Unirse", GUILayout.Width(80)))
                {
                    JoinLobbyById(lobby.Id);
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
        }

        GUILayout.Space(10);
        if (GUILayout.Button("Volver"))
        {
            currentState = UIState.MainMenu;
        }

        if (!string.IsNullOrEmpty(statusMessage))
        {
            GUILayout.Label(statusMessage);
        }

        GUILayout.EndArea();
    }

    private void DrawConnectedStatus()
    {
        Rect area = new Rect(10, 10, 300, 150);
        GUI.Box(area, "", boxStyle);
        GUILayout.BeginArea(new Rect(area.x + 10, area.y + 10, area.width - 20, area.height - 20));

        string role = "";
        if (NetworkManager.Singleton.IsHost) role = "HOST";
        else if (NetworkManager.Singleton.IsServer) role = "SERVER";
        else if (NetworkManager.Singleton.IsClient) role = "CLIENT";

        GUILayout.Label($"Conectado como: {role}", headerStyle);
        GUILayout.Space(5);
        GUILayout.Label($"ClientId: {NetworkManager.Singleton.LocalClientId}");
        GUILayout.Label($"Jugadores: {NetworkManager.Singleton.ConnectedClients.Count}");

        if (RelayManager.Instance != null && !string.IsNullOrEmpty(RelayManager.Instance.JoinCode))
        {
            GUILayout.Label($"Relay Code: {RelayManager.Instance.JoinCode}");
        }

        GUILayout.Space(10);
        if (GUILayout.Button("Desconectar"))
        {
            Disconnect();
        }

        GUILayout.EndArea();
    }

    // ============ ACCIONES ============

    private async void QuickJoinOrCreate()
    {
        currentState = UIState.JoiningLobby;
        statusMessage = "Buscando partida...";

        try
        {
            await LobbyManager.Instance.QuickJoin();
            currentState = UIState.InLobby;
            statusMessage = "";
        }
        catch (System.Exception e)
        {
            statusMessage = $"Error: {e.Message}";
            currentState = UIState.MainMenu;
        }
    }

    private async void CreateNewLobby()
    {
        currentState = UIState.CreatingLobby;
        statusMessage = "Creando partida...";

        try
        {
            await LobbyManager.Instance.CreateLobby($"{playerNameInput}'s Game", 4, false);
            currentState = UIState.InLobby;
            statusMessage = "";
        }
        catch (System.Exception e)
        {
            statusMessage = $"Error: {e.Message}";
            currentState = UIState.MainMenu;
        }
    }

    private async void BrowseLobbies()
    {
        currentState = UIState.BrowsingLobbies;
        statusMessage = "Cargando...";
        await RefreshLobbyList();
    }

    private async System.Threading.Tasks.Task RefreshLobbyList()
    {
        try
        {
            lobbies = await LobbyManager.Instance.RefreshLobbies();
            statusMessage = "";
        }
        catch (System.Exception e)
        {
            statusMessage = $"Error: {e.Message}";
        }
    }

    private async void JoinLobbyById(string lobbyId)
    {
        currentState = UIState.JoiningLobby;
        statusMessage = "Uniéndose...";

        try
        {
            await LobbyManager.Instance.JoinLobbyById(lobbyId);
            currentState = UIState.InLobby;
            statusMessage = "";
        }
        catch (System.Exception e)
        {
            statusMessage = $"Error: {e.Message}";
            currentState = UIState.BrowsingLobbies;
        }
    }

    private async void JoinByCode(string code)
    {
        currentState = UIState.JoiningLobby;
        statusMessage = "Uniéndose con código...";

        try
        {
            await LobbyManager.Instance.JoinLobbyByCode(code);
            currentState = UIState.InLobby;
            statusMessage = "";
        }
        catch (System.Exception e)
        {
            statusMessage = $"Error: {e.Message}";
            currentState = UIState.MainMenu;
        }
    }

    private async void StartGame()
    {
        statusMessage = "Iniciando partida...";
        
        // Marcar el lobby como iniciado para que los clientes lo detecten
        await LobbyManager.Instance.MarkGameAsStarted();

        // Esperar para dar tiempo a los clientes de detectarlo via polling
        // El polling es cada 1.5s, así que esperamos 2.5s para asegurar
        Debug.Log("[NetworkUI] Esperando que los clientes detecten el inicio...");
        await System.Threading.Tasks.Task.Delay(2500);

        // El host inicia Netcode
        Debug.Log("[NetworkUI] Iniciando como Host...");
        NetworkManager.Singleton.StartHost();
        currentState = UIState.Connected;
        statusMessage = "";
    }

    private async void LeaveLobby()
    {
        await LobbyManager.Instance.LeaveLobby();
        currentState = UIState.MainMenu;
        statusMessage = "";
    }

    private async void Disconnect()
    {
        NetworkManager.Singleton.Shutdown();
        await LobbyManager.Instance.LeaveLobby();
        currentState = UIState.MainMenu;
        statusMessage = "";
    }
}
