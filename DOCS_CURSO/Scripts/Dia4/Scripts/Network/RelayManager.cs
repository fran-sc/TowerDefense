using System;
using System.Linq;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

/// <summary>
/// Gestiona la conexión mediante Unity Relay.
/// Relay permite conectar jugadores sin necesidad de abrir puertos
/// ni conocer IPs públicas - todo pasa por servidores de Unity.
/// </summary>
public class RelayManager : MonoBehaviour
{
    public static RelayManager Instance { get; private set; }

    /// <summary>
    /// Código de 6 caracteres que los clientes usan para unirse.
    /// Solo el Host lo genera.
    /// </summary>
    public string JoinCode { get; private set; }

    /// <summary>
    /// Indica si estamos conectados a Relay.
    /// </summary>
    public bool IsRelayConnected { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    /// <summary>
    /// HOST: Crea una allocation en Relay y configura el transporte.
    /// Retorna el JoinCode que los clientes necesitan.
    /// </summary>
    /// <param name="maxPlayers">Máximo de jugadores (sin contar el host)</param>
    public async Task<string> CreateRelayAllocation(int maxPlayers = 3)
    {
        try
        {
            Debug.Log($"[Relay] Creando allocation para {maxPlayers} jugadores...");

            // Solicitar allocation a Unity Relay
            // maxPlayers es sin contar el host, así que para 4 jugadores pasamos 3
            Allocation allocation = await RelayService.Instance.CreateAllocationAsync(maxPlayers);

            // Obtener el JoinCode - es lo que comparten los jugadores para unirse
            JoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

            Debug.Log($"[Relay] Allocation creada. JoinCode: {JoinCode}");

            // Configurar el transporte de Netcode para usar Relay
            ConfigureTransportAsHost(allocation);

            IsRelayConnected = true;
            return JoinCode;
        }
        catch (RelayServiceException e)
        {
            Debug.LogError($"[Relay] Error al crear allocation: {e.Message}");
            throw;
        }
    }

    /// <summary>
    /// CLIENT: Se une a una allocation existente usando el JoinCode.
    /// Incluye reintentos automáticos en caso de fallo.
    /// </summary>
    /// <param name="joinCode">Código de 6 caracteres del host</param>
    /// <param name="maxRetries">Número máximo de reintentos</param>
    public async Task JoinRelayAllocation(string joinCode, int maxRetries = 3)
    {
        RelayServiceException lastException = null;

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                Debug.Log($"[Relay] Intento {attempt}/{maxRetries} - Uniéndose con código: {joinCode}...");

                // Unirse a la allocation del host
                JoinAllocation joinAllocation = await RelayService.Instance.JoinAllocationAsync(joinCode);

                Debug.Log("[Relay] Unido a la allocation exitosamente.");

                // Configurar el transporte de Netcode para usar Relay
                ConfigureTransportAsClient(joinAllocation);

                JoinCode = joinCode;
                IsRelayConnected = true;
                return; // Éxito!
            }
            catch (RelayServiceException e)
            {
                lastException = e;
                Debug.LogWarning($"[Relay] Intento {attempt} fallido: {e.Message}");

                if (attempt < maxRetries)
                {
                    // Esperar antes de reintentar (incrementando el delay)
                    int delayMs = attempt * 500;
                    Debug.Log($"[Relay] Esperando {delayMs}ms antes de reintentar...");
                    await System.Threading.Tasks.Task.Delay(delayMs);
                }
            }
        }

        // Si llegamos aquí, todos los intentos fallaron
        Debug.LogError($"[Relay] Todos los reintentos fallaron: {lastException?.Message}");
        throw lastException;
    }

    /// <summary>
    /// Configura UnityTransport para el HOST usando los datos de Relay.
    /// </summary>
    private void ConfigureTransportAsHost(Allocation allocation)
    {
        var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();

        // Obtener el endpoint DTLS (encriptado)
        var endpoint = allocation.ServerEndpoints.First(e => e.ConnectionType == "dtls");

        // Construir RelayServerData con todos los parámetros requeridos
        var relayServerData = new RelayServerData(
            endpoint.Host,
            (ushort)endpoint.Port,
            allocation.AllocationIdBytes,
            allocation.ConnectionData,
            allocation.ConnectionData, // Para el host, hostConnectionData = connectionData
            allocation.Key,
            endpoint.Secure
        );

        transport.SetRelayServerData(relayServerData);

        Debug.Log($"[Relay] Transporte configurado como HOST. Region: {allocation.Region}");
    }

    /// <summary>
    /// Configura UnityTransport para el CLIENT usando los datos de Relay.
    /// </summary>
    private void ConfigureTransportAsClient(JoinAllocation joinAllocation)
    {
        var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();

        // Obtener el endpoint DTLS (encriptado)
        var endpoint = joinAllocation.ServerEndpoints.First(e => e.ConnectionType == "dtls");

        // Construir RelayServerData con todos los parámetros requeridos
        var relayServerData = new RelayServerData(
            endpoint.Host,
            (ushort)endpoint.Port,
            joinAllocation.AllocationIdBytes,
            joinAllocation.ConnectionData,
            joinAllocation.HostConnectionData, // Para clientes, es diferente
            joinAllocation.Key,
            endpoint.Secure
        );

        transport.SetRelayServerData(relayServerData);

        Debug.Log("[Relay] Transporte configurado como CLIENT.");
    }

    /// <summary>
    /// Limpia el estado cuando se desconecta.
    /// </summary>
    public void Cleanup()
    {
        JoinCode = null;
        IsRelayConnected = false;
    }
}
