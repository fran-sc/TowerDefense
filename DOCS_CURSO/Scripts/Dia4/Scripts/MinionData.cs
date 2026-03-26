using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Estado replicado del minion: vida, equipo, si está vivo.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: mismo patrón que HeroData pero más simple
/// ═══════════════════════════════════════════════════════════════
/// Los minions son server-owned (Spawn(), no SpawnAsPlayerObject()).
/// Por eso toda la lógica de daño y muerte corre solo en el servidor,
/// y los clientes simplemente reciben los NetworkVariables actualizados.
///
/// Diferencias con HeroData:
///   · No hay respawn (el minion se destruye al morir)
///   · No hay XP ni Level propios (da XP al héroe que lo mata)
///   · No hay IsAlive como trigger de efectos complejos (solo Despawn)
/// </summary>
public class MinionData : NetworkBehaviour, IHasHealth
{
    // ─────────────────────────────────────────────────────────────
    // Configuración en Inspector
    // ─────────────────────────────────────────────────────────────

    [Header("Stats")]
    [Tooltip("Vida máxima del minion.")]
    [SerializeField] private int maxHealth = 100;

    [Tooltip("Daño base por golpe.")]
    [SerializeField] private int damage = 15;

    // ─────────────────────────────────────────────────────────────
    // NetworkVariables — replicados a todos los clientes
    //
    // Mismo patrón que HeroData:
    //   ReadPerm: Everyone → todos los clientes pueden leer
    //   WritePerm: Server  → solo el servidor puede escribir
    // ─────────────────────────────────────────────────────────────

    public NetworkVariable<int> Team = new(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> Health = new(
        100,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    public NetworkVariable<int> MaxHealth = new(
        100,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    /// <summary>
    /// Cuando IsAlive pasa a false, el minion está muerto y siendo destruido.
    /// MinionAI lo usa para dejar de targetearlo antes de que Unity lo destruya.
    /// </summary>
    public NetworkVariable<bool> IsAlive = new(
        true,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // ─────────────────────────────────────────────────────────────
    // Propiedades de solo lectura (no necesitan ser NetworkVariables
    // porque son constantes del prefab, no cambian en runtime)
    // ─────────────────────────────────────────────────────────────

    /// <summary>Daño que inflige este minion por ataque. Leído por MinionAI.</summary>
    public int Damage => damage;

    // IHasHealth
    public float CurrentHealth => Health.Value;
    public float MaximumHealth => MaxHealth.Value;
    public bool  Alive         => IsAlive.Value;

    // ═════════════════════════════════════════════════════════════
    // INICIALIZACIÓN — llamado por MinionSpawner en el servidor
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Configura el minion con su equipo.
    /// Debe llamarse DESPUÉS de NetworkObject.Spawn() para que
    /// las NetworkVariables ya estén activas y se repliquen.
    /// </summary>
    public void Initialize(int team)
    {
        // Esta validación evita llamadas accidentales desde clientes.
        if (!IsServer) return;

        Team.Value      = team;
        MaxHealth.Value = maxHealth;
        Health.Value    = maxHealth;
        IsAlive.Value   = true;
    }

    // ═════════════════════════════════════════════════════════════
    // DAÑO Y MUERTE — solo en el servidor
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Aplica daño al minion. Solo el servidor puede llamar este método.
    /// Lo llama MinionAI cuando un minion enemigo ataca.
    /// </summary>
    public void TakeDamage(int amount)
    {
        if (!IsServer || !IsAlive.Value) return;

        Health.Value = Mathf.Max(0, Health.Value - amount);

        if (Health.Value <= 0)
            Die();
    }

    private void Die()
    {
        // Marcar como muerto ANTES de Despawn.
        // MinionAI en todos los clientes del servidor leerá IsAlive = false
        // y dejará de targetearlo, evitando NullReferenceException.
        IsAlive.Value = false;

        // Despawn(destroy: true) → destruye el GameObject en todos los clientes.
        // No hay respawn para minions: simplemente desaparecen.
        GetComponent<NetworkObject>().Despawn(destroy: true);
    }
}
