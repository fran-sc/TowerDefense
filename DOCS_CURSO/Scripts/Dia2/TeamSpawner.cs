using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Spawnea jugadores asignándoles un equipo automáticamente.
/// Reemplaza NetworkPlayerSpawner del Día 1.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: ¿Por qué reemplazamos NetworkPlayerSpawner?
/// ═══════════════════════════════════════════════════════════════
/// En el Día 1 usamos el spawner automático de Netcode (PlayerPrefab
/// en el NetworkManager). Este funciona bien para un solo jugador,
/// pero no nos permite:
///   · Elegir en qué punto del mapa aparece cada jugador
///   · Asignar un equipo al spawnear
///   · Tener lógica personalizada de balanceo de equipos
///
/// TeamSpawner toma el control manual del spawn:
///   1. Desactivamos el PlayerPrefab automático del NetworkManager
///   2. Nos suscribimos a OnClientConnectedCallback
///   3. Instanciamos y spawneamos el prefab nosotros mismos
///   4. Asignamos el equipo via NetworkVariable después del Spawn
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: SpawnAsPlayerObject vs Spawn
/// ═══════════════════════════════════════════════════════════════
/// Spawn()                → el servidor es el dueño (para NPCs, proyectiles)
/// SpawnAsPlayerObject()  → el cliente especificado es el dueño (para héroes)
///
/// La diferencia importa para:
///   · IsOwner: true solo en el cliente dueño → controla el héroe
///   · ClientNetworkTransform: el dueño envía su posición al servidor
///   · ServerRpc con RequireOwnership: solo el dueño puede invocarlos
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: OnClientConnectedCallback — event del servidor
/// ═══════════════════════════════════════════════════════════════
/// Este evento se dispara en el servidor cada vez que un cliente
/// completa la conexión (handshake de Netcode finalizado).
///
/// IMPORTANTE — el host no dispara su propio callback:
/// El host es el primer "cliente" pero su conexión ocurre ANTES
/// de que podamos suscribirnos. Por eso lo spawneamos manualmente
/// en OnNetworkSpawn con LocalClientId.
///
/// ═══════════════════════════════════════════════════════════════
/// RESPONSABILIDAD DE ESTE SCRIPT
/// ═══════════════════════════════════════════════════════════════
/// Solo el servidor ejecuta la lógica de spawn y asignación de equipo.
/// Los clientes reciben los objetos spawneados automáticamente via Netcode.
/// El equipo se asigna con NetworkVariable → todos los clientes
/// reciben el valor y colorean al héroe correspondientemente.
/// </summary>
public class TeamSpawner : NetworkBehaviour
{
    [Header("Prefab del héroe")]
    [SerializeField] private GameObject heroPrefab;

    [Header("Spawn points por equipo")]
    [SerializeField] private Transform[] spawnPointsTeamA; // equipo rojo
    [SerializeField] private Transform[] spawnPointsTeamB; // equipo azul

    // ─────────────────────────────────────────────────────────────
    // Contadores de equipo — solo en el servidor
    //
    // No necesitan ser NetworkVariables porque solo el servidor
    // necesita saber cuántos jugadores tiene cada equipo para
    // decidir el próximo spawn. Los clientes nunca lean estos valores.
    // ─────────────────────────────────────────────────────────────

    private int _teamACount;
    private int _teamBCount;

    // ═════════════════════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    public override void OnNetworkSpawn()
    {
        // Solo el servidor gestiona el spawn de jugadores.
        // Los clientes no hacen nada en este script.
        if (!IsServer) return;

        // Suscribirse al evento de conexión de clientes.
        // A partir de aquí, cada nuevo cliente disparará OnClientConnected.
        NetworkManager.OnClientConnectedCallback += OnClientConnected;

        // ── Spawn manual del host ─────────────────────────────────
        // Llamamos SpawnHeroForClient directamente (no OnClientConnected),
        // porque OnClientConnected tiene el guard de LocalClientId que
        // bloquea precisamente esta llamada manual.
        int hostTeam = _teamACount <= _teamBCount ? 0 : 1;
        if (hostTeam == 0) _teamACount++;
        else               _teamBCount++;
        SpawnHeroForClient(NetworkManager.LocalClientId, hostTeam);
    }

    public override void OnNetworkDespawn()
    {
        // Desuscribirse al apagar la sesión.
        // Si no lo hacemos, el callback queda "colgado" y puede
        // causar errores o fugas de memoria en futuras sesiones.
        if (!IsServer) return;
        NetworkManager.OnClientConnectedCallback -= OnClientConnected;
    }

    // ═════════════════════════════════════════════════════════════
    // CONEXIÓN DE NUEVO CLIENTE
    // ═════════════════════════════════════════════════════════════

    private void OnClientConnected(ulong clientId)
    {
        // En Netcode 2.7.0+, el callback se dispara también para el host.
        // Como ya lo spawneamos manualmente en OnNetworkSpawn(), ignoramos
        // su clientId aquí para evitar un segundo helicóptero duplicado.
        if (clientId == NetworkManager.LocalClientId) return;

        // ── Balanceo de equipos: alternar A y B ──────────────────
        // Regla simple: el equipo con menos jugadores recibe al siguiente.
        // Si están igualados, va al equipo A (desempate arbitrario).
        //
        // Con 4 jugadores: A, B, A, B → balance perfecto.
        // Con 3 jugadores: A, B, A → A tiene 1 más (inevitable con impar).
        int team;
        if (_teamACount <= _teamBCount)
        {
            team = 0;       // equipo A (rojo)
            _teamACount++;
        }
        else
        {
            team = 1;       // equipo B (azul)
            _teamBCount++;
        }

        SpawnHeroForClient(clientId, team);
    }

    // ═════════════════════════════════════════════════════════════
    // SPAWN + ASIGNACIÓN DE EQUIPO
    // ═════════════════════════════════════════════════════════════

    private void SpawnHeroForClient(ulong clientId, int team)
    {
        // ── Seleccionar el spawn point del equipo ─────────────────
        // Cada equipo tiene un array de spawn points.
        // Usamos módulo (%) para no salirse del array si hay más
        // jugadores que spawn points (raro, pero seguro).
        Transform[] points = team == 0 ? spawnPointsTeamA : spawnPointsTeamB;

        // slotIndex: el enésimo jugador del equipo ocupa el enésimo punto.
        // _teamACount ya fue incrementado antes, así que restamos 1.
        int slotIndex     = team == 0 ? _teamACount - 1 : _teamBCount - 1;
        Transform spawnPt = points[slotIndex % points.Length];

        // ── Instanciar en el servidor ─────────────────────────────
        // Instantiate crea el GameObject solo en el servidor todavía.
        // No se replica hasta que llamemos Spawn().
        GameObject heroInstance = Instantiate(heroPrefab, spawnPt.position, spawnPt.rotation);

        // ── Spawnear en la red con ownership asignado al cliente ──
        // SpawnAsPlayerObject(clientId) hace DOS cosas:
        //   1. Replica el objeto a todos los clientes (igual que Spawn())
        //   2. Asigna la "ownership" al cliente con ese ID
        //
        // El cliente propietario verá IsOwner = true en sus scripts.
        // Los demás clientes verán IsOwner = false.
        //
        // destroyWithScene: true → el héroe se destruye si la escena se descarga.
        // (útil para evitar "fantasmas" entre escenas)
        NetworkObject netObj = heroInstance.GetComponent<NetworkObject>();
        netObj.SpawnAsPlayerObject(clientId, destroyWithScene: true);

        // ── Asignar equipo via NetworkVariable ────────────────────
        // ORDEN IMPORTANTE: esta línea va DESPUÉS de SpawnAsPlayerObject.
        //
        // ¿Por qué? NetworkVariables solo se pueden escribir cuando el
        // NetworkObject ya está inicializado (spawneado). Si lo hiciéramos
        // ANTES del Spawn, Netcode no podría replicar el cambio.
        //
        // Cuando escribimos Team.Value aquí:
        //   → Netcode lo replica a todos los clientes
        //   → OnTeamChanged() se dispara en cada cliente
        //   → El héroe se colorea rojo (A) o azul (B) en todos los PCs
        HeroData heroData = heroInstance.GetComponent<HeroData>();
        heroData.Team.Value = team;
        heroData.SetSpawnPosition(spawnPt.position);

        Debug.Log($"[TeamSpawner] ClientId {clientId} → Equipo {(team == 0 ? "A" : "B")} en {spawnPt.name}");
    }
}
