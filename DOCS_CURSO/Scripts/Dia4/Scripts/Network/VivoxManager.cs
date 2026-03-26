using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Vivox;
using UnityEngine;

/// <summary>
/// Gestiona el chat de voz usando Unity Vivox.
/// Soporta dos canales: equipo (solo compañeros) y all-chat (todos).
///
/// Flujo:
///   1. Initialize()  — llamado automáticamente la primera vez que se necesita
///   2. JoinTeamChannel(teamId) — al spawnear el héroe (owner only)
///   3. SetChannel()  — el jugador cambia entre equipo / todos con un botón
///   4. LeaveAllChannels() — al terminar la partida
/// </summary>
public class VivoxManager : MonoBehaviour
{
    public static VivoxManager Instance { get; private set; }

    // ─────────────────────────────────────────────────────────────
    // Nombres de canal
    // ─────────────────────────────────────────────────────────────

    private const string ALL_CHANNEL = "moba_allchat";
    private string _teamChannel;   // "moba_team_0" o "moba_team_1"

    // ─────────────────────────────────────────────────────────────
    // Estado
    // ─────────────────────────────────────────────────────────────

    public enum VoiceChannel { None, Team, All, Muted }

    /// <summary>Canal activo actualmente. La UI lo lee para mostrar el label del botón.</summary>
    public VoiceChannel ActiveChannel { get; private set; } = VoiceChannel.None;

    private bool _isInitialized;
    private bool _isLoggedIn;

    // ─────────────────────────────────────────────────────────────
    // Lifecycle
    // ─────────────────────────────────────────────────────────────

    private void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        if (_isLoggedIn)
            _ = VivoxService.Instance.LogoutAsync();
    }

    // ─────────────────────────────────────────────────────────────
    // Inicialización
    // ─────────────────────────────────────────────────────────────

    private async Task Initialize()
    {
        if (_isInitialized) return;

        try
        {
            // Vivox requiere que Unity Services esté inicializado primero.
            // UnityServices.InitializeAsync() es seguro llamarlo múltiples veces.
            if (UnityServices.State != ServicesInitializationState.Initialized)
                await UnityServices.InitializeAsync();

            // Autenticación anónima si no está hecha aún
            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();

            await VivoxService.Instance.InitializeAsync();
            _isInitialized = true;
            Debug.Log("[Vivox] Inicializado.");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Vivox] Error al inicializar: {e.Message}");
            throw;
        }
    }

    private async Task EnsureLoggedIn()
    {
        if (_isLoggedIn) return;

        await Initialize();

        try
        {
            string playerId = AuthenticationService.Instance.PlayerId;
            await VivoxService.Instance.LoginAsync(new LoginOptions { DisplayName = playerId });
            _isLoggedIn = true;
            Debug.Log("[Vivox] Login correcto.");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Vivox] Error en login: {e.Message}");
            throw;
        }
    }

    // ─────────────────────────────────────────────────────────────
    // API pública
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Llamar al spawnear el héroe (owner only).
    /// Se une al canal de equipo por defecto.
    /// </summary>
    public async void JoinTeamChannel(int teamId)
    {
        try
        {
            await EnsureLoggedIn();

            _teamChannel = $"moba_team_{teamId}";

            await VivoxService.Instance.JoinGroupChannelAsync(
                _teamChannel, ChatCapability.AudioOnly);

            ActiveChannel = VoiceChannel.Team;
            Debug.Log($"[Vivox] Canal de equipo activo: {_teamChannel}");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Vivox] Error al unirse al canal de equipo: {e.Message}");
        }
    }

    /// <summary>
    /// Cicla entre Team → All → Muted → Team.
    /// Llamar desde el botón de UI.
    /// </summary>
    public async void ToggleChannel()
    {
        if (!_isLoggedIn) return;

        try
        {
            switch (ActiveChannel)
            {
                case VoiceChannel.Team:
                    // Team → All
                    if (!string.IsNullOrEmpty(_teamChannel))
                        await VivoxService.Instance.LeaveChannelAsync(_teamChannel);
                    await VivoxService.Instance.JoinGroupChannelAsync(
                        ALL_CHANNEL, ChatCapability.AudioOnly);
                    ActiveChannel = VoiceChannel.All;
                    Debug.Log("[Vivox] Canal all-chat activo.");
                    break;

                case VoiceChannel.All:
                    // All → Muted: salir de todos los canales y mutear micrófono
                    await VivoxService.Instance.LeaveAllChannelsAsync();
                    VivoxService.Instance.MuteInputDevice();
                    ActiveChannel = VoiceChannel.Muted;
                    Debug.Log("[Vivox] Muteado.");
                    break;

                case VoiceChannel.Muted:
                    // Muted → Team: desmutear y volver al canal de equipo
                    VivoxService.Instance.UnmuteInputDevice();
                    if (!string.IsNullOrEmpty(_teamChannel))
                        await VivoxService.Instance.JoinGroupChannelAsync(
                            _teamChannel, ChatCapability.AudioOnly);
                    ActiveChannel = VoiceChannel.Team;
                    Debug.Log($"[Vivox] Canal de equipo activo: {_teamChannel}");
                    break;
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Vivox] Error al cambiar canal: {e.Message}");
        }
    }

    /// <summary>
    /// Llamar al terminar la partida (GameManager.ShowGameOverUI).
    /// </summary>
    public async void LeaveAllChannels()
    {
        if (!_isLoggedIn) return;

        try
        {
            await VivoxService.Instance.LeaveAllChannelsAsync();
            ActiveChannel = VoiceChannel.None;
            Debug.Log("[Vivox] Salió de todos los canales.");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[Vivox] Error al salir de canales: {e.Message}");
        }
    }
}
