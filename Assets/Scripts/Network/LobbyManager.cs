using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;

/// <summary>
/// Gestiona Unity Lobby Service para matchmaking.
/// Permite crear lobbies, buscarlos y unirse a ellos.
/// </summary>
public class LobbyManager : MonoBehaviour
{
    public static LobbyManager Instance { get; private set; }

    /// <summary>
    /// Lobby actual en el que estamos (null si no estamos en ninguno).
    /// </summary>
    public Lobby CurrentLobby { get; private set; }

    /// <summary>
    /// Lista de lobbies disponibles (actualizada por RefreshLobbies).
    /// </summary>
    public List<Lobby> AvailableLobbies { get; private set; } = new List<Lobby>();

    /// <summary>
    /// Indica si Unity Services está inicializado y autenticado.
    /// </summary>
    public bool IsInitialized { get; private set; }

    /// <summary>
    /// Nombre del jugador (para mostrar en el lobby).
    /// </summary>
    public string PlayerName { get; set; } = "Player";

    /// <summary>
    /// Se dispara cuando el host inicia la partida.
    /// Los clientes deben escuchar esto para iniciar su conexión.
    /// </summary>
    public event Action OnGameStarted;

    // Key para guardar el JoinCode de Relay en los datos del lobby
    private const string KEY_RELAY_CODE = "RelayJoinCode";
    private const string KEY_GAME_MODE = "GameMode";
    private const string KEY_GAME_STARTED = "GameStarted";

    // Para el heartbeat del lobby (mantenerlo activo)
    private float heartbeatTimer;
    private const float HEARTBEAT_INTERVAL = 15f;

    // Para polling del lobby (detectar cambios)
    private float pollTimer;
    //private const float POLL_INTERVAL = 2.5f; // Polling cada 2.5 segundos (evita rate limiting)
    private const float POLL_INTERVAL = 3f; // Polling cada 2.5 segundos (evita rate limiting)
    private bool gameStartedHandled = false; // Para evitar disparar OnGameStarted múltiples veces

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Update()
    {
        HandleLobbyHeartbeat();
        HandleLobbyPolling();
    }

    /// <summary>
    /// Envía heartbeat periódico para mantener el lobby activo.
    /// Solo el host debe hacerlo.
    /// </summary>
    private async void HandleLobbyHeartbeat()
    {
        if (CurrentLobby == null) return;
        if (!IsLobbyHost()) return;

        heartbeatTimer += Time.deltaTime;
        if (heartbeatTimer >= HEARTBEAT_INTERVAL)
        {
            heartbeatTimer = 0;
            try
            {
                await LobbyService.Instance.SendHeartbeatPingAsync(CurrentLobby.Id);
                
                // También refrescar el lobby para ver nuevos jugadores
                CurrentLobby = await LobbyService.Instance.GetLobbyAsync(CurrentLobby.Id);
            }
            catch (LobbyServiceException e)
            {
                Debug.LogWarning($"[Lobby] Heartbeat fallido: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Polling periódico para detectar cambios en el lobby.
    /// Todos lo usan - el host para ver jugadores, clientes para detectar inicio.
    /// </summary>
    private bool isPolling = false; // Evitar polling concurrente
    private float rateLimitBackoff = 0f; // Backoff cuando hay rate limiting

    private async void HandleLobbyPolling()
    {
        if (CurrentLobby == null) return;
        if (isPolling) return; // Evitar llamadas concurrentes

        // Si hay backoff activo, esperar
        if (rateLimitBackoff > 0)
        {
            rateLimitBackoff -= Time.deltaTime;
            return;
        }

        pollTimer += Time.deltaTime;
        if (pollTimer >= POLL_INTERVAL)
        {
            pollTimer = 0;
            isPolling = true;
            
            try
            {
                CurrentLobby = await LobbyService.Instance.GetLobbyAsync(CurrentLobby.Id);

                // Solo los clientes verifican si el juego empezó
                if (!IsLobbyHost() && !gameStartedHandled)
                {
                    if (CurrentLobby.Data != null && 
                        CurrentLobby.Data.TryGetValue(KEY_GAME_STARTED, out var gameStarted))
                    {
                        if (gameStarted.Value == "true")
                        {
                            gameStartedHandled = true; // Solo una vez
                            Debug.Log("[Lobby] El host inició el juego! Conectando...");
                            OnGameStarted?.Invoke();
                        }
                    }
                }
            }
            catch (LobbyServiceException e)
            {
                // Si es rate limiting, aplicar backoff
                if (e.Message.Contains("Too Many Requests") || e.Message.Contains("429"))
                {
                    rateLimitBackoff = 5f; // Esperar 5 segundos antes de reintentar
                    Debug.LogWarning("[Lobby] Rate limit - esperando 5s...");
                }
                else
                {
                    Debug.LogWarning($"[Lobby] Polling fallido: {e.Message}");
                }
            }
            finally
            {
                isPolling = false;
            }
        }
    }

    /// <summary>
    /// Inicializa Unity Services y autentica al jugador de forma anónima.
    /// DEBE llamarse antes de usar cualquier servicio.
    /// </summary>
    public async Task InitializeUnityServices()
    {
        if (IsInitialized) return;

        try
        {
            Debug.Log("[Lobby] Inicializando Unity Services...");

            // Inicializar todos los servicios de Unity
            await UnityServices.InitializeAsync();

            // Autenticación anónima - cada dispositivo obtiene un ID único
            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
                Debug.Log($"[Lobby] Autenticado. PlayerId: {AuthenticationService.Instance.PlayerId}");
            }

            IsInitialized = true;
            Debug.Log("[Lobby] Unity Services inicializado correctamente.");
        }
        catch (Exception e)
        {
            Debug.LogError($"[Lobby] Error al inicializar: {e.Message}");
            throw;
        }
    }

    /// <summary>
    /// HOST: Crea un nuevo lobby y configura Relay.
    /// </summary>
    /// <param name="lobbyName">Nombre visible del lobby</param>
    /// <param name="maxPlayers">Máximo de jugadores (incluyendo host)</param>
    /// <param name="isPrivate">Si es privado, solo se puede unir con código</param>
    public async Task<Lobby> CreateLobby(string lobbyName, int maxPlayers = 4, bool isPrivate = false)
    {
        try
        {
            Debug.Log($"[Lobby] Creando lobby '{lobbyName}' para {maxPlayers} jugadores...");

            // Primero crear la allocation de Relay
            string relayJoinCode = await RelayManager.Instance.CreateRelayAllocation(maxPlayers - 1);
            Debug.Log($"[Lobby] RelayCode obtenido: {relayJoinCode}");

            // Opciones del lobby
            var options = new CreateLobbyOptions
            {
                IsPrivate = isPrivate,
                Player = CreatePlayer(),
                Data = new Dictionary<string, DataObject>
                {
                    // Guardar el JoinCode de Relay en los datos del lobby
                    // Los clientes lo leerán para conectarse
                    { KEY_RELAY_CODE, new DataObject(DataObject.VisibilityOptions.Member, relayJoinCode) },
                    { KEY_GAME_MODE, new DataObject(DataObject.VisibilityOptions.Public, "MOBA_2v2") }
                }
            };

            // Crear el lobby en el servicio
            CurrentLobby = await LobbyService.Instance.CreateLobbyAsync(lobbyName, maxPlayers, options);

            Debug.Log($"[Lobby] ========================================");
            Debug.Log($"[Lobby] LOBBY CREADO EXITOSAMENTE");
            Debug.Log($"[Lobby] Nombre: {CurrentLobby.Name}");
            Debug.Log($"[Lobby] Lobby ID: {CurrentLobby.Id}");
            Debug.Log($"[Lobby] CÓDIGO PARA UNIRSE: {CurrentLobby.LobbyCode}");
            Debug.Log($"[Lobby] ========================================");

            return CurrentLobby;
        }
        catch (LobbyServiceException e)
        {
            Debug.LogError($"[Lobby] Error al crear lobby: {e.Message}");
            throw;
        }
    }

    /// <summary>
    /// CLIENT: Busca lobbies públicos disponibles.
    /// </summary>
    public async Task<List<Lobby>> RefreshLobbies()
    {
        try
        {
            var options = new QueryLobbiesOptions
            {
                Count = 20, // Máximo de lobbies a mostrar
                Filters = new List<QueryFilter>
                {
                    // Solo lobbies con espacio disponible
                    new QueryFilter(QueryFilter.FieldOptions.AvailableSlots, "0", QueryFilter.OpOptions.GT)
                },
                Order = new List<QueryOrder>
                {
                    // Ordenar por fecha de creación (más nuevos primero)
                    new QueryOrder(false, QueryOrder.FieldOptions.Created)
                }
            };

            var response = await LobbyService.Instance.QueryLobbiesAsync(options);
            AvailableLobbies = response.Results;

            Debug.Log($"[Lobby] Encontrados {AvailableLobbies.Count} lobbies disponibles.");

            return AvailableLobbies;
        }
        catch (LobbyServiceException e)
        {
            Debug.LogError($"[Lobby] Error al buscar lobbies: {e.Message}");
            return new List<Lobby>();
        }
    }

    /// <summary>
    /// Obtiene el Relay JoinCode del lobby, con reintentos si no está disponible.
    /// </summary>
    private async Task<string> GetRelayCodeWithRetry(int maxRetries = 5)
    {
        for (int i = 0; i < maxRetries; i++)
        {
            // Refrescar datos del lobby
            try
            {
                CurrentLobby = await LobbyService.Instance.GetLobbyAsync(CurrentLobby.Id);
            }
            catch (LobbyServiceException e)
            {
                Debug.LogWarning($"[Lobby] Error al refrescar lobby: {e.Message}");
            }

            // Verificar si el relay code está disponible
            if (CurrentLobby.Data != null && 
                CurrentLobby.Data.TryGetValue(KEY_RELAY_CODE, out var relayData) &&
                !string.IsNullOrEmpty(relayData.Value))
            {
                Debug.Log($"[Lobby] RelayCode obtenido: {relayData.Value}");
                return relayData.Value;
            }

            Debug.Log($"[Lobby] RelayCode no disponible, reintento {i + 1}/{maxRetries}...");
            await Task.Delay(500); // Esperar 500ms entre reintentos
        }

        throw new System.Exception("RelayCode no disponible después de múltiples reintentos");
    }

    /// <summary>
    /// CLIENT: Se une a un lobby por su ID.
    /// </summary>
    public async Task<Lobby> JoinLobbyById(string lobbyId)
    {
        try
        {
            Debug.Log($"[Lobby] Uniéndose al lobby {lobbyId}...");

            var options = new JoinLobbyByIdOptions
            {
                Player = CreatePlayer()
            };

            CurrentLobby = await LobbyService.Instance.JoinLobbyByIdAsync(lobbyId, options);

            // Obtener el JoinCode de Relay con reintentos
            string relayCode = await GetRelayCodeWithRetry();

            // Conectarse a Relay
            await RelayManager.Instance.JoinRelayAllocation(relayCode);

            Debug.Log($"[Lobby] Unido al lobby: {CurrentLobby.Name}");

            return CurrentLobby;
        }
        catch (LobbyServiceException e)
        {
            Debug.LogError($"[Lobby] Error al unirse: {e.Message}");
            throw;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Lobby] Error: {e.Message}");
            throw;
        }
    }

    /// <summary>
    /// CLIENT: Se une a un lobby usando el código de lobby (para lobbies privados).
    /// </summary>
    public async Task<Lobby> JoinLobbyByCode(string lobbyCode)
    {
        try
        {
            Debug.Log($"[Lobby] ========================================");
            Debug.Log($"[Lobby] Intentando unirse con código: '{lobbyCode}'");
            Debug.Log($"[Lobby] ========================================");

            var options = new JoinLobbyByCodeOptions
            {
                Player = CreatePlayer()
            };

            CurrentLobby = await LobbyService.Instance.JoinLobbyByCodeAsync(lobbyCode, options);
            Debug.Log($"[Lobby] Unido al lobby '{CurrentLobby.Name}' exitosamente");

            // Obtener el JoinCode de Relay con reintentos
            string relayCode = await GetRelayCodeWithRetry();

            // Conectarse a Relay
            await RelayManager.Instance.JoinRelayAllocation(relayCode);

            Debug.Log($"[Lobby] Unido al lobby: {CurrentLobby.Name}");

            return CurrentLobby;
        }
        catch (LobbyServiceException e)
        {
            Debug.LogError($"[Lobby] Error al unirse: {e.Message}");
            throw;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Lobby] Error: {e.Message}");
            throw;
        }
    }

    /// <summary>
    /// Quickmatch: intenta unirse a cualquier lobby disponible, si no hay, crea uno.
    /// </summary>
    public async Task<Lobby> QuickJoin()
    {
        try
        {
            Debug.Log("[Lobby] Intentando QuickJoin...");

            var options = new QuickJoinLobbyOptions
            {
                Player = CreatePlayer()
            };

            CurrentLobby = await LobbyService.Instance.QuickJoinLobbyAsync(options);

            // Obtener el JoinCode de Relay con reintentos
            string relayCode = await GetRelayCodeWithRetry();
            await RelayManager.Instance.JoinRelayAllocation(relayCode);

            Debug.Log($"[Lobby] QuickJoin exitoso: {CurrentLobby.Name}");

            return CurrentLobby;
        }
        catch (LobbyServiceException e)
        {
            // Código 16006 = no hay lobbies disponibles
            if (e.Reason == LobbyExceptionReason.NoOpenLobbies)
            {
                Debug.Log("[Lobby] No hay lobbies, creando uno nuevo...");
                return await CreateLobby($"Game_{UnityEngine.Random.Range(1000, 9999)}");
            }

            Debug.LogError($"[Lobby] Error en QuickJoin: {e.Message}");
            throw;
        }
    }

    /// <summary>
    /// HOST: Marca el lobby indicando que el juego empezó.
    /// Los clientes detectarán esto via polling y se conectarán.
    /// </summary>
    public async Task MarkGameAsStarted()
    {
        if (!IsLobbyHost()) return;

        try
        {
            Debug.Log("[Lobby] Marcando juego como iniciado...");

            var options = new UpdateLobbyOptions
            {
                Data = new Dictionary<string, DataObject>
                {
                    { KEY_GAME_STARTED, new DataObject(DataObject.VisibilityOptions.Member, "true") }
                }
            };

            CurrentLobby = await LobbyService.Instance.UpdateLobbyAsync(CurrentLobby.Id, options);
            Debug.Log("[Lobby] Lobby actualizado - juego iniciado.");
        }
        catch (LobbyServiceException e)
        {
            Debug.LogError($"[Lobby] Error al marcar juego iniciado: {e.Message}");
        }
    }

    /// <summary>
    /// Sale del lobby actual.
    /// </summary>
    public async Task LeaveLobby()
    {
        if (CurrentLobby == null) return;

        try
        {
            string playerId = AuthenticationService.Instance.PlayerId;

            if (IsLobbyHost())
            {
                // Si somos el host, eliminar el lobby
                await LobbyService.Instance.DeleteLobbyAsync(CurrentLobby.Id);
                Debug.Log("[Lobby] Lobby eliminado.");
            }
            else
            {
                // Si somos cliente, solo salir
                await LobbyService.Instance.RemovePlayerAsync(CurrentLobby.Id, playerId);
                Debug.Log("[Lobby] Salido del lobby.");
            }

            CurrentLobby = null;
            gameStartedHandled = false; // Reset para próximo lobby
            RelayManager.Instance.Cleanup();
        }
        catch (LobbyServiceException e)
        {
            Debug.LogWarning($"[Lobby] Error al salir: {e.Message}");
            CurrentLobby = null;
            gameStartedHandled = false;
        }
    }

    /// <summary>
    /// Verifica si somos el host del lobby actual.
    /// </summary>
    public bool IsLobbyHost()
    {
        if (CurrentLobby == null) return false;
        return CurrentLobby.HostId == AuthenticationService.Instance.PlayerId;
    }

    /// <summary>
    /// Crea un objeto Player con nuestros datos.
    /// </summary>
    private Unity.Services.Lobbies.Models.Player CreatePlayer()
    {
        return new Unity.Services.Lobbies.Models.Player
        {
            Data = new Dictionary<string, PlayerDataObject>
            {
                { "PlayerName", new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, PlayerName) }
            }
        };
    }

    /// <summary>
    /// Obtiene el JoinCode de Relay del lobby actual.
    /// </summary>
    public string GetRelayJoinCode()
    {
        if (CurrentLobby == null) return null;
        if (!CurrentLobby.Data.ContainsKey(KEY_RELAY_CODE)) return null;
        return CurrentLobby.Data[KEY_RELAY_CODE].Value;
    }
}
