using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Spawnea oleadas de minions periódicamente desde ambos lados de la línea.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: NetworkBehaviour server-only
/// ═══════════════════════════════════════════════════════════════
/// MinionSpawner es un NetworkBehaviour pero solo el servidor ejecuta
/// lógica. Los clientes se deshabilitan en OnNetworkSpawn.
///
/// ¿Por qué NetworkBehaviour y no MonoBehaviour?
/// Para poder usar IsServer de forma fiable. Un MonoBehaviour normal
/// no tiene acceso a ese flag.
///
/// ═══════════════════════════════════════════════════════════════
/// SETUP EN UNITY
/// ═══════════════════════════════════════════════════════════════
/// 1. Crear un GameObject vacío en la escena → añadir este script
///    y un NetworkObject.
/// 2. Asignar en el Inspector:
///    · Minion Prefab → el prefab del minion (con NetworkObject,
///      NetworkTransform, MinionData, MinionAI, Collider en layer Minion)
///    · Spawn Team A/B → Transforms en el mapa (puntos de spawn)
///    · Goal Team A/B  → Transforms de destino (base del enemigo)
/// 3. Registrar el Minion Prefab en NetworkManager → Network Prefabs list.
///
/// ═══════════════════════════════════════════════════════════════
/// LAYOUT DE LA LÍNEA
/// ═══════════════════════════════════════════════════════════════
///
///   [Base A] ←─── Goal B         Goal A ───→ [Base B]
///   [Spawn A] ──────────────────────────── [Spawn B]
///
///   Equipo A: nace en Spawn A, camina hacia Goal A (base B)
///   Equipo B: nace en Spawn B, camina hacia Goal B (base A)
///
/// </summary>
public class MinionSpawner : NetworkBehaviour
{
    [Header("Prefab del minion")]
    [Tooltip("Prefab con NetworkObject + NetworkTransform + MinionData + MinionAI + Collider (layer Minion).")]
    [SerializeField] private GameObject minionPrefab;

    [Header("Equipo A (rojo) →")]
    [Tooltip("Punto de spawn de los minions del equipo A.")]
    [SerializeField] private Transform spawnTeamA;

    [Tooltip("Destino de los minions del equipo A (base del equipo B).")]
    [SerializeField] private Transform goalTeamA;

    [Header("← Equipo B (azul)")]
    [Tooltip("Punto de spawn de los minions del equipo B.")]
    [SerializeField] private Transform spawnTeamB;

    [Tooltip("Destino de los minions del equipo B (base del equipo A).")]
    [SerializeField] private Transform goalTeamB;

    [Header("Config de oleadas")]
    [Tooltip("Segundos hasta la primera oleada tras iniciar la partida.")]
    [SerializeField] private float firstWaveDelay = 5f;

    [Tooltip("Segundos entre oleadas consecutivas.")]
    [SerializeField] private float waveInterval = 30f;

    [Tooltip("Cantidad de minions por equipo por oleada.")]
    [SerializeField] private int minionsPerWave = 3;

    [Tooltip("Separación lateral entre minions de la misma oleada (metros).")]
    [SerializeField] private float minionSpacing = 1.8f;

    // ═════════════════════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    public override void OnNetworkSpawn()
    {
        // Solo el servidor spawnea minions.
        // Los clientes no ejecutan nada de este script: reciben los
        // minions spawneados automáticamente via Netcode.
        if (!IsServer)
        {
            enabled = false;
            return;
        }

        StartCoroutine(WaveLoop());
    }

    // ═════════════════════════════════════════════════════════════
    // OLEADAS
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Bucle infinito de oleadas. Espera el delay inicial y luego
    /// spawnea una oleada cada waveInterval segundos.
    ///
    /// Usamos IEnumerator + WaitForSeconds en vez de un timer en Update()
    /// porque es más legible y no requiere trackear un float de tiempo.
    /// </summary>
    private IEnumerator WaveLoop()
    {
        yield return new WaitForSeconds(firstWaveDelay);

        while (true)
        {
            SpawnWave();
            yield return new WaitForSeconds(waveInterval);
        }
    }

    private void SpawnWave()
    {
        for (int i = 0; i < minionsPerWave; i++)
        {
            // ── Calcular offset lateral ───────────────────────────────
            // Distribuimos los minions perpendiculares a la línea de avance
            // para que no se apilen en el mismo punto.
            //
            // Fórmula: centrar el grupo en el spawn point.
            //   Con 3 minions y spacing 1.8:  -1.8, 0, +1.8
            //   Con 4 minions y spacing 1.8:  -2.7, -0.9, +0.9, +2.7
            float lateralOffset = (i - (minionsPerWave - 1) / 2f) * minionSpacing;

            // Usamos spawnTeamA.right para que el offset sea perpendicular
            // a la orientación del spawn point (apunta hacia donde van los minions).
            Vector3 posA = spawnTeamA.position + spawnTeamA.right * lateralOffset;
            Vector3 posB = spawnTeamB.position + spawnTeamB.right * lateralOffset;

            SpawnMinion(posA, team: 0, goal: goalTeamA.position);
            SpawnMinion(posB, team: 1, goal: goalTeamB.position);
        }

        Debug.Log($"[MinionSpawner] Oleada: {minionsPerWave} minions por equipo spawneados.");
    }

    /// <summary>
    /// Instancia, spawnea en la red y configura un minion.
    ///
    /// ORDEN IMPORTANTE:
    ///   1. Instantiate  → crea el GO en el servidor (sin replicar)
    ///   2. Spawn()      → replica a todos los clientes (server-owned)
    ///   3. Initialize() → escribe NetworkVariables (requiere estar spawneado)
    ///   4. SetGoal()    → asigna destino en la IA (servidor únicamente)
    ///
    /// Los pasos 3 y 4 van DESPUÉS del Spawn porque las NetworkVariables
    /// solo se pueden escribir cuando el NetworkObject ya está activo.
    /// </summary>
    private void SpawnMinion(Vector3 position, int team, Vector3 goal)
    {
        // ── POOL: obtener del pool en vez de Instantiate ─────────────
        // El pool reactiva un GameObject existente (o crea uno nuevo si
        // se agotó). Esto evita garbage collection y reduce tráfico de red.
        if (NetworkObjectPool.Instance == null)
        {
            Debug.LogError("[MinionSpawner] NetworkObjectPool.Instance es null. " +
                "Asegúrate de tener un GameObject con el componente NetworkObjectPool en la escena.");
            return;
        }
        GameObject go = NetworkObjectPool.Instance.Get(minionPrefab, position, Quaternion.identity);

        // Spawn() sin clientId → el servidor es el owner del minion.
        // Distinto a SpawnAsPlayerObject() que le da el ownership al cliente.
        go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);

        // Configurar equipo y stats (después del Spawn).
        go.GetComponent<MinionData>().Initialize(team);

        // Asignar destino a la IA (solo en el servidor; los clientes tienen MinionAI desactivado).
        go.GetComponent<MinionAI>().SetGoal(goal);
    }
}
