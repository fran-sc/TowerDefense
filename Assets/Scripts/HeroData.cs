using System.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Estado replicado del héroe: equipo, salud, XP y nivel.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: NetworkVariable — estado compartido automático
/// ═══════════════════════════════════════════════════════════════
/// Un NetworkVariable<T> es una variable que:
///   · Vive en el SERVIDOR (fuente de verdad)
///   · Se replica AUTOMÁTICAMENTE a todos los clientes al cambiar
///   · Dispara un evento OnValueChanged en cada cliente receptor
///
/// Comparación con RPC:
///   NetworkVariable → para estado PERSISTENTE que cambia frecuentemente
///                     (salud, XP, nivel) — todos necesitan el valor actual
///   ClientRpc       → para eventos ONE-SHOT (explosión, anuncio de oleada)
///                     — no tienen "valor actual", solo ocurren
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: Permisos de lectura y escritura
/// ═══════════════════════════════════════════════════════════════
/// NetworkVariableReadPermission.Everyone  → todos los clientes leen
/// NetworkVariableReadPermission.Owner     → solo el owner lee
///
/// NetworkVariableWritePermission.Server   → solo el servidor escribe
/// NetworkVariableWritePermission.Owner    → el owner puede escribir
///
/// En este proyecto usamos Everyone/Server:
///   · Everyone: todos deben saber la salud de cada héroe (health bars)
///   · Server: nadie más que el servidor puede modificar valores de juego
///     (seguridad básica anti-cheat)
///
/// ═══════════════════════════════════════════════════════════════
/// RESPONSABILIDAD DE ESTE SCRIPT
/// ═══════════════════════════════════════════════════════════════
/// Este script es el "modelo" del héroe. Solo tiene datos y lógica
/// de negocio (daño, level-up, respawn). No tiene input ni UI.
/// La UI la implementarán los callbacks OnXxxChanged (por ahora, Debug.Log).
/// El input lo gestiona HeroAttack y HeliController.
/// </summary>
public class HeroData : NetworkBehaviour
{
    // ─────────────────────────────────────────────────────────────
    // Configuración (no son de red — son constantes del diseño)
    // ─────────────────────────────────────────────────────────────

    [Header("Salud")]
    [Tooltip("Salud máxima al nivel 1.")]
    [SerializeField] private int   baseMaxHealth  = 200;

    [Tooltip("Salud adicional que se gana por nivel.")]
    [SerializeField] private int   healthPerLevel = 50;

    [Tooltip("Segundos hasta el respawn tras morir.")]
    [SerializeField] private float respawnDelay   = 5f;

    /// <summary>HeroDeathFX lo lee para mostrar el countdown correcto.</summary>
    public float RespawnDelay => respawnDelay;

    // ─────────────────────────────────────────────────────────────
    // Posición de spawn — asignada por TeamSpawner al crear el héroe.
    // Se usa para reposicionar al héroe al respawnear.
    // No es NetworkVariable porque solo el servidor la necesita
    // y la envía al owner via ClientRpc al respawnear.
    // ─────────────────────────────────────────────────────────────
    private Vector3 _spawnPosition;

    /// <summary>
    /// TeamSpawner llama este método al crear el héroe para guardar
    /// la posición donde debe volver al respawnear.
    /// </summary>
    public void SetSpawnPosition(Vector3 pos) => _spawnPosition = pos;

    [Header("Progresión")]
    [Tooltip("XP acumulado necesario para alcanzar cada nivel. Índice = nivel.")]
    [SerializeField] private int[] xpThresholds = { 0, 100, 250, 450, 700 };
    // Ejemplo: xpThresholds[2] = 250 → nivel 2 requiere 250 XP acumulados.

    // ─────────────────────────────────────────────────────────────
    // NetworkVariables — estado replicado (fuente de verdad: servidor)
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 0 = Equipo A (rojo) | 1 = Equipo B (azul) | -1 = sin asignar aún.
    /// TeamSpawner lo setea al conectarse. OnTeamChanged cambia el color del héroe.
    /// </summary>
    public NetworkVariable<int> Team = new NetworkVariable<int>(
        -1,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    /// <summary>Salud actual. Al llegar a 0 → Die() en el servidor.</summary>
    public NetworkVariable<int> Health = new NetworkVariable<int>(
        0,                                      // 0 inicial; el servidor lo setea en OnNetworkSpawn
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    /// <summary>Salud máxima. Crece con el nivel.</summary>
    public NetworkVariable<int> MaxHealth = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    /// <summary>XP total acumulado. Aumenta al matar enemigos.</summary>
    public NetworkVariable<int> XP = new NetworkVariable<int>(
        0,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    /// <summary>Nivel actual (1–5). Aumenta cuando XP supera el umbral del siguiente nivel.</summary>
    public NetworkVariable<int> Level = new NetworkVariable<int>(
        1,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    /// <summary>
    /// True = vivo y jugable. False = muerto, esperando respawn.
    /// HeliController y HeroAttack leen este valor para bloquear el input.
    /// Los demás clientes lo leen para ocultar/mostrar el héroe.
    /// </summary>
    public NetworkVariable<bool> IsAlive = new NetworkVariable<bool>(
        true,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server
    );

    // ═════════════════════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    public override void OnNetworkSpawn()
    {
        // ── Inicializar valores en el servidor ───────────────────
        // Solo el servidor escribe NetworkVariables.
        // Si un cliente lo intentara, Netcode lo ignoraría silenciosamente.
        if (IsServer)
        {
            MaxHealth.Value = baseMaxHealth;
            Health.Value    = baseMaxHealth;
        }

        // ── Suscribirse a cambios en TODOS los clientes ──────────
        // OnValueChanged recibe (valorAnterior, valorNuevo).
        // Usamos el descarte '_' para el valor anterior cuando no lo necesitamos.
        //
        // Estos callbacks corren en el cliente (incluso en el host que es
        // ambos). Son el punto correcto para actualizar la UI y efectos locales.
        Health.OnValueChanged  += (_, val) => OnHealthChanged(val);
        Level.OnValueChanged   += (_, val) => OnLevelChanged(val);
        XP.OnValueChanged      += (_, val) => OnXPChanged(val);
        Team.OnValueChanged    += (_, val) => OnTeamChanged(val);
        IsAlive.OnValueChanged += (_, val) => OnAliveChanged(val);

        // ── Inicializar UI con el estado actual ──────────────────
        // Si un cliente se une a mitad de la partida, OnValueChanged
        // NO se dispara por los cambios que ocurrieron antes de su conexión.
        // Llamamos manualmente a los callbacks para que la UI arranque
        // con los valores correctos desde el primer frame.
        //
        // Solo llamamos los más críticos (visibles desde el inicio):
        OnTeamChanged(Team.Value);   // color del héroe
        OnAliveChanged(IsAlive.Value); // visibilidad
    }

    // ═════════════════════════════════════════════════════════════
    // API DEL SERVIDOR — métodos que modifican NetworkVariables
    //
    // Todos tienen 'if (!IsServer) return' como primera línea.
    // En un proyecto más robusto usarías [ServerRpc] para que los
    // clientes soliciten estas acciones. Aquí los llamamos directamente
    // desde código que ya corre en el servidor (HeroAttack.AutoAttackServerRpc,
    // RocketProjectile.OnTriggerEnter, etc.).
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Reduce la salud del héroe. Si llega a 0, inicia la muerte.
    /// Solo ejecutar desde código que corre en IsServer.
    /// </summary>
    public void TakeDamage(int amount)
    {
        if (!IsServer) return;
        if (!IsAlive.Value) return; // no se puede dañar a un héroe ya muerto

        // Mathf.Max(0, ...) para que la salud nunca sea negativa.
        Health.Value = Mathf.Max(0, Health.Value - amount);

        // El cambio en Health.Value dispara OnValueChanged en todos
        // los clientes → sus health bars se actualizan automáticamente.

        if (Health.Value <= 0)
            Die();
    }

    /// <summary>
    /// Añade XP al héroe y verifica si debe subir de nivel.
    /// Solo ejecutar desde código que corre en IsServer.
    /// </summary>
    public void GainXP(int amount)
    {
        if (!IsServer) return;

        XP.Value += amount;
        CheckLevelUp();
    }

    // ═════════════════════════════════════════════════════════════
    // LÓGICA INTERNA DEL SERVIDOR
    // ═════════════════════════════════════════════════════════════

    private void CheckLevelUp()
    {
        // Solo subimos UN nivel a la vez aunque el XP supere varios umbrales.
        // (Para el curso esto es suficiente; un MOBA real haría un bucle.)
        int nextLevel = Level.Value + 1;
        if (nextLevel >= xpThresholds.Length) return; // ya estamos en nivel máximo

        if (XP.Value >= xpThresholds[nextLevel])
        {
            Level.Value     = nextLevel;
            MaxHealth.Value = baseMaxHealth + (nextLevel - 1) * healthPerLevel;

            // Curación completa al subir de nivel (igual que en LoL hasta cierto punto)
            Health.Value = MaxHealth.Value;

            Debug.Log($"[HeroData] ClientId {OwnerClientId} → Nivel {nextLevel}!");
        }
    }

    private void Die()
    {
        // IsAlive.Value = false dispara OnAliveChanged en todos los clientes:
        // ocultan el héroe, bloquean el input, etc.
        IsAlive.Value = false;
        StartCoroutine(RespawnAfterDelay());
    }

    private IEnumerator RespawnAfterDelay()
    {
        // El coroutine corre en el servidor. Esperamos el respawn delay.
        yield return new WaitForSeconds(respawnDelay);

        // Restaurar salud y marcar como vivo.
        // Esto dispara OnAliveChanged → todos los clientes muestran el héroe de nuevo.
        Health.Value  = MaxHealth.Value;
        IsAlive.Value = true;

        // Notificar al owner para que se reposicione en su base.
        // Enviamos la posición guardada por TeamSpawner al crear el héroe.
        // ClientRpc llega a todos, pero filtramos por IsOwner dentro.
        RespawnClientRpc(_spawnPosition);
    }

    // ═════════════════════════════════════════════════════════════
    // RPC DE RESPAWN
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// El servidor avisa a todos cuando un héroe respawna.
    /// Solo el owner se reposiciona; los demás simplemente ven
    /// cómo el héroe vuelve a aparecer (via IsAlive.OnValueChanged).
    /// </summary>
    [ClientRpc]
    private void RespawnClientRpc(Vector3 spawnPos)
    {
        // Solo el owner del héroe ejecuta la reposición.
        // Los demás clientes ya verán el cambio por IsAlive.OnValueChanged
        // + la posición se replica via ClientNetworkTransform.
        if (!IsOwner) return;

        // Teletransportar al punto de spawn original.
        // ClientNetworkTransform replicará esta posición al servidor y
        // de ahí a los demás clientes automáticamente.
        transform.position = spawnPos;

        Debug.Log($"[HeroData] Respawn en {spawnPos}");
    }

    // ═════════════════════════════════════════════════════════════
    // CALLBACKS LOCALES — responder a cambios de NetworkVariable
    //
    // Estos métodos NO son de red. Corren localmente en cada cliente
    // cuando Netcode replica un cambio de NetworkVariable.
    // Son el lugar correcto para actualizar la UI y efectos visuales.
    // ═════════════════════════════════════════════════════════════

    private void OnHealthChanged(int val)
    {
        // TODO: actualizar health bar en el HUD
        // Ejemplo: healthBar.fillAmount = (float)val / MaxHealth.Value;
        Debug.Log($"[HeroData] Salud: {val}/{MaxHealth.Value}");
    }

    private void OnLevelChanged(int val)
    {
        // TODO: animación de level-up, actualizar indicador de nivel en HUD
        Debug.Log($"[HeroData] ¡Nivel {val}!");
    }

    private void OnXPChanged(int val)
    {
        // TODO: actualizar barra de XP en HUD
        // Cálculo del progreso al siguiente nivel:
        // int next = Level.Value + 1;
        // float progress = (float)(val - xpThresholds[Level.Value]) /
        //                  (xpThresholds[next] - xpThresholds[Level.Value]);
    }

    private void OnTeamChanged(int val)
    {
        if (val < 0) return; // todavía sin equipo asignado

        // Colorear el héroe visualmente según el equipo.
        // Rojo = Equipo A, Azul = Equipo B.
        // Esto corre en TODOS los clientes: todos ven los colores correctos.
        Renderer rend = GetComponentInChildren<Renderer>();
        if (rend != null)
            rend.material.color = val == 0 ? Color.red : Color.blue;

        Debug.Log($"[HeroData] Equipo {(val == 0 ? "A (rojo)" : "B (azul)")}");
    }

    private void OnAliveChanged(bool alive)
    {
        // Ocultar/mostrar el mesh del héroe.
        // Cuando IsAlive vuelve a true (respawn), el héroe reaparece para todos.
        Renderer rend = GetComponentInChildren<Renderer>();
        if (rend != null) rend.enabled = alive;

        // Nota: HeliController y HeroAttack leen IsAlive.Value directamente
        // en sus Update() para bloquear el input. No necesitamos avisarles desde aquí.
        Debug.Log($"[HeroData] → {(alive ? "Vivo" : $"Muerto — respawn en {respawnDelay}s")}");
    }
}
