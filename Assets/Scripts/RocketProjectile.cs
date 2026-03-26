using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Proyectil del cohete (habilidad Q del héroe).
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: Proyectiles en red — quién mueve, quién detecta
/// ═══════════════════════════════════════════════════════════════
/// Un proyectil en un juego multijugador tiene dos problemas:
///
///   PROBLEMA 1 — ¿Quién lo mueve?
///   Si cada cliente lo moviera independientemente, habría
///   discrepancias: para un cliente el cohete impacta, para otro pasa
///   de largo. El servidor debe ser la única fuente de verdad.
///
///   SOLUCIÓN: Solo el servidor ejecuta el Update() de movimiento.
///   NetworkTransform (en el prefab) sincroniza la posición resultante
///   a todos los clientes en cada frame.
///
///   PROBLEMA 2 — ¿Quién detecta la colisión?
///   Misma respuesta: solo el servidor. Si el cliente detectara
///   colisiones, un cheater podría hacer que su cohete siempre impacte.
///
///   SOLUCIÓN: OnTriggerEnter tiene `if (!IsServer) return` como
///   primera línea. Los clientes nunca aplican daño.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: Initialize() ANTES de Spawn() — patrón fundamental
/// ═══════════════════════════════════════════════════════════════
/// Cuando llamamos NetworkObject.Spawn(), Netcode inmediatamente
/// comienza a replicar el objeto a todos los clientes. Esto puede
/// ocurrir en el mismo frame o en el siguiente.
///
/// Si configuramos el proyectil DESPUÉS del Spawn(), existe riesgo
/// de que los clientes reciban el objeto antes de que esté listo:
///   · _ownerTeam = 0 por defecto → el cohete no golpea a nadie
///   · _ownerLevel = 0 → daño escalado incorrectamente
///
/// Secuencia correcta (en FireRocketServerRpc de HeroAttack):
///   1. Instantiate(rocketPrefab, ...)     ← crea en el servidor
///   2. proj.Initialize(...)               ← configura datos del dueño
///   3. netObj.Spawn(destroyWithScene: true) ← ahora sí replicar
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: Despawn(destroy: true) vs Destroy()
/// ═══════════════════════════════════════════════════════════════
/// Destroy(gameObject)              → destruye el objeto SOLO en el servidor.
///                                    Los clientes siguen viendo el cohete.
///
/// GetComponent<NetworkObject>().Despawn(destroy: true)
///                                → avisa a todos los clientes que destruyan
///                                  su copia del objeto. Sincronizado.
///
/// Regla: para NetworkObjects, siempre usar Despawn, nunca Destroy directo.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: Invoke vs Coroutine para auto-destrucción
/// ═══════════════════════════════════════════════════════════════
/// Usamos Invoke(nameof(DestroyRocket), lifetime) en OnNetworkSpawn.
/// Esto es equivalente a StartCoroutine(DestroyAfter(lifetime)) pero
/// más conciso para un simple delay sin lógica adicional.
///
/// nameof(DestroyRocket) es preferible a la string "DestroyRocket"
/// porque el compilador lo valida: si renombramos el método, el
/// compilador da error en lugar de fallar silenciosamente en runtime.
/// </summary>
public class RocketProjectile : NetworkBehaviour
{
    // ─────────────────────────────────────────────────────────────
    // Configuración en Inspector
    // ─────────────────────────────────────────────────────────────

    [Header("Configuración")]
    [Tooltip("Velocidad del cohete en unidades/segundo.")]
    [SerializeField] private float speed    = 30f;

    [Tooltip("Daño base. Se escala con el nivel del dueño.")]
    [SerializeField] private int   damage   = 40;

    [Tooltip("XP que gana el atacante si el cohete mata al enemigo.")]
    [SerializeField] private int   xpReward = 40;

    [Tooltip("Segundos hasta auto-destruirse si no impacta nada.")]
    [SerializeField] private float lifetime = 5f;

    // ─────────────────────────────────────────────────────────────
    // Datos del dueño — seteados por Initialize() antes del Spawn()
    //
    // ¿Por qué no son NetworkVariables?
    // Son datos de configuración que no cambian durante el vuelo del cohete.
    // Solo el servidor los necesita (para calcular daño y detectar equipo).
    // Los clientes no necesitan leerlos; solo ven el cohete moverse.
    // NetworkVariables para esto consumiría ancho de banda innecesariamente.
    // ─────────────────────────────────────────────────────────────

    private ulong _ownerClientId;
    private int   _ownerTeam;
    private int   _ownerLevel;

    /// <summary>
    /// False hasta que Initialize() sea llamado.
    /// Guard en Update() para no mover un proyectil no configurado.
    /// (Protección defensiva: en la práctica Initialize siempre se
    /// llama antes del Spawn, pero es buena práctica verificarlo.)
    /// </summary>
    private bool _initialized;

    // ═════════════════════════════════════════════════════════════
    // INICIALIZACIÓN — ANTES del Spawn (en el servidor)
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Configurar el proyectil con los datos del héroe que lo disparó.
    ///
    /// LLAMAR SIEMPRE antes de NetworkObject.Spawn().
    /// Ver HeroAttack.FireRocketServerRpc() para el orden correcto.
    ///
    /// Parámetros:
    ///   ownerClientId → para dar XP al dueño si mata al enemigo
    ///   ownerTeam     → para no golpear a aliados (friendly fire off)
    ///   ownerLevel    → para escalar el daño con el nivel del héroe
    /// </summary>
    public void Initialize(ulong ownerClientId, int ownerTeam, int ownerLevel)
    {
        _ownerClientId = ownerClientId;
        _ownerTeam     = ownerTeam;
        _ownerLevel    = ownerLevel;
        _initialized   = true;
    }

    // ═════════════════════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    public override void OnNetworkSpawn()
    {
        // Solo el servidor programa la auto-destrucción.
        // Los clientes no necesitan hacer nada en OnNetworkSpawn:
        // su única responsabilidad es mostrar la posición replicada.
        if (!IsServer) return;

        // Auto-destruir después del tiempo de vida máximo.
        // Si el cohete no impacta nada en 'lifetime' segundos, desaparece.
        // Esto evita proyectiles "fantasma" volando para siempre si fallan.
        Invoke(nameof(DestroyRocket), lifetime);
    }

    // ═════════════════════════════════════════════════════════════
    // MOVIMIENTO — solo en el servidor
    // ═════════════════════════════════════════════════════════════

    private void Update()
    {
        // Guard doble:
        //   !IsServer    → los clientes NO mueven el cohete
        //   !_initialized → protección por si Initialize no fue llamado
        //
        // NetworkTransform (en el prefab) toma la posición que el servidor
        // calcula aquí y la envía a todos los clientes automáticamente.
        // Los clientes no ven este Update(); solo reciben la posición.
        if (!IsServer || !_initialized) return;

        // Movimiento hacia adelante (transform.forward = dirección del Quaternion.LookRotation
        // que se setea en HeroAttack.FireRocketServerRpc al instanciar el prefab).
        // Es lineal: no hay gravedad ni curva.
        transform.position += transform.forward * speed * Time.deltaTime;
    }

    // ═════════════════════════════════════════════════════════════
    // COLISIÓN — solo en el servidor
    // ═════════════════════════════════════════════════════════════

    private void OnTriggerEnter(Collider other)
    {
        // Regla fundamental: solo el servidor aplica daño.
        // Los clientes pueden tener sus propias físicas locales,
        // pero nunca deben modificar el estado del juego.
        if (!IsServer) return;

        // ── ¿Impactamos un héroe o un minion? ────────────────────────
        // El cohete daña cualquier objeto con HeroData o MinionData.
        // Si impacta el terreno u obstáculos sin estos componentes, no pasa nada.
        // (El Invoke(DestroyRocket, lifetime) lo destruirá eventualmente.)
        HeroData   heroTarget   = other.GetComponent<HeroData>();
        MinionData minionTarget = other.GetComponent<MinionData>();
        if (heroTarget == null && minionTarget == null) return;

        // ── Friendly fire desactivado ─────────────────────────────
        int targetTeam = heroTarget != null ? heroTarget.Team.Value : minionTarget.Team.Value;
        if (targetTeam == _ownerTeam) return;

        // ── Solo objetivos vivos ──────────────────────────────────
        bool wasAlive = heroTarget != null ? heroTarget.IsAlive.Value : minionTarget.IsAlive.Value;
        if (!wasAlive) return;

        // ── Calcular y aplicar daño ───────────────────────────────
        int scaledDamage = damage + (_ownerLevel - 1) * 10;

        if (heroTarget != null)
            heroTarget.TakeDamage(scaledDamage);
        else
            minionTarget.TakeDamage(scaledDamage);

        // ── XP por kill ───────────────────────────────────────────
        bool isNowDead = heroTarget != null ? !heroTarget.IsAlive.Value : !minionTarget.IsAlive.Value;
        if (isNowDead)
        {
            if (NetworkManager.ConnectedClients.TryGetValue(_ownerClientId, out var client))
                client.PlayerObject.GetComponent<HeroData>().GainXP(xpReward);
        }

        // Destruir el cohete al impactar — independientemente de si mató o no.
        // El cohete no atraviesa objetivos.
        DestroyRocket();
    }

    // ═════════════════════════════════════════════════════════════
    // POOL: RESET AL DESPAWNEAR
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Se llama cuando Netcode despawnea el cohete (antes de devolverlo al pool).
    /// Limpiamos el estado para que al reutilizar no queden datos de la vida anterior.
    /// </summary>
    public override void OnNetworkDespawn()
    {
        _initialized = false;

        // Cancelar el Invoke de auto-destrucción por si queda pendiente.
        // SetActive(false) también lo cancela, pero ser explícito no cuesta nada.
        CancelInvoke(nameof(DestroyRocket));
    }

    // ═════════════════════════════════════════════════════════════
    // DESTRUCCIÓN SINCRONIZADA
    // ═════════════════════════════════════════════════════════════

    private void DestroyRocket()
    {
        // Guard: solo el servidor puede destruir NetworkObjects.
        // (En la práctica, DestroyRocket siempre se llama desde código
        // de servidor, pero el guard es buena práctica defensiva.)
        if (!IsServer) return;

        // Despawn(destroy: true):
        //   → El servidor elimina el objeto de la red
        //   → Todos los clientes destruyen su copia automáticamente
        //   → destroy: true significa que también llamará Destroy(gameObject)
        //
        // Si usáramos solo Destroy(gameObject) aquí, el servidor destruiría
        // su copia, pero los clientes seguirían viendo el cohete volando
        // eternamente (o hasta que Netcode detecte la inconsistencia).
        GetComponent<NetworkObject>().Despawn(destroy: true);
    }
}
