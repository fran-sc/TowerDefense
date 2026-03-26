using Unity.Netcode;
using UnityEngine;

/// <summary>
/// IA del minion: camina en línea recta hacia la base enemiga y pelea
/// contra los minions enemigos que encuentra en el camino.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: IA server-side con posición replicada via NetworkTransform
/// ═══════════════════════════════════════════════════════════════
/// Los minions son server-owned → el servidor es quien mueve el transform.
/// El componente NetworkTransform (en el prefab) replica esa posición
/// a todos los clientes automáticamente.
///
/// Por eso en OnNetworkSpawn():
///   Si !IsServer → enabled = false → los clientes no ejecutan Update()
///
/// Los clientes solo reciben la posición/rotación replicada y la muestran.
/// Esto es lo OPUESTO al héroe (que usa ClientNetworkTransform y es el
/// cliente quien mueve su propio personaje).
///
/// ═══════════════════════════════════════════════════════════════
/// COMPORTAMIENTO (máquina de estados simple)
/// ═══════════════════════════════════════════════════════════════
///   1. SIN ENEMIGOS EN RANGO → caminar hacia la base enemiga (goal)
///   2. ENEMIGO EN RANGO DE AGGRO pero fuera de rango de ataque
///      → acercarse al enemigo (tiene prioridad sobre caminar)
///   3. ENEMIGO EN RANGO DE ATAQUE → detenerse y atacar (cooldown)
///
/// Si el target muere → volver a buscar. Si no hay nadie → seguir caminando.
/// </summary>
public class MinionAI : NetworkBehaviour
{
    // ─────────────────────────────────────────────────────────────
    // Configuración en Inspector
    // ─────────────────────────────────────────────────────────────

    [Header("Movimiento")]
    [Tooltip("Velocidad en unidades/segundo caminando hacia la base enemiga.")]
    [SerializeField] private float moveSpeed = 3f;

    [Header("Combate")]
    [Tooltip("Radio de detección: si hay un enemigo más cerca que esto, lo targeteamos.")]
    [SerializeField] private float aggroRange = 6f;

    [Tooltip("Radio de ataque: distancia a la que golpeamos. Debe ser menor que aggroRange.")]
    [SerializeField] private float attackRange = 2f;

    [Tooltip("Segundos entre ataques consecutivos.")]
    [SerializeField] private float attackCooldown = 1.5f;

    [Header("Detección de enemigos")]
    [Tooltip("Radio de búsqueda de enemigos. Debe ser >= aggroRange.")]
    [SerializeField] private float searchRadius = 8f;

    // ─────────────────────────────────────────────────────────────
    // Estado interno — solo en el servidor
    // ─────────────────────────────────────────────────────────────

    private MinionData _data;

    /// <summary>Posición de la base enemiga. Asignada por MinionSpawner tras el Spawn.</summary>
    private Vector3 _goalPosition;

    /// <summary>Target actual: puede ser MinionData, TowerData o BaseData. Null = sin target.</summary>
    private Component _currentTarget;

    private float _nextAttackTime;

    // ═════════════════════════════════════════════════════════════
    // INICIALIZACIÓN — llamado por MinionSpawner en el servidor
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Define el destino final del minion (posición de la base enemiga).
    /// MinionSpawner llama este método después de Spawn() y después de Initialize().
    /// </summary>
    public void SetGoal(Vector3 goalPosition)
    {
        _goalPosition = goalPosition;

        // Orientar el minion hacia su destino al nacer.
        Vector3 dir = goalPosition - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.LookRotation(dir);
    }

    public override void OnNetworkSpawn()
    {
        // ── POOL: resetear estado al re-spawnear ──────────────────
        // Cuando el pool reutiliza este objeto, OnNetworkSpawn() se llama
        // de nuevo. Limpiamos el estado de la "vida anterior":
        //   · _currentTarget podría apuntar a un minion que ya no existe
        //   · _nextAttackTime podría estar en el futuro y bloquear ataques
        //   · enabled podría ser false (un cliente lo desactivó en la vida anterior)
        _currentTarget  = null;
        _nextAttackTime = 0f;
        enabled         = true;

        // ── La IA solo corre en el servidor ─────────────────────────
        // Los clientes reciben posición y rotación via NetworkTransform.
        // Si los clientes ejecutaran Update(), moverían el transform localmente
        // y pelearían contra la posición replicada → jitter o teletransportación.
        if (!IsServer)
        {
            enabled = false;
            return;
        }

        _data = GetComponent<MinionData>();
    }

    // ═════════════════════════════════════════════════════════════
    // LOOP DE IA — solo en el servidor
    // ═════════════════════════════════════════════════════════════

    private void Update()
    {
        // Guard: no procesar si el minion está muerto.
        // IsAlive se pone en false justo antes del Despawn, así que
        // este guard evita el frame de "zombie" entre die y destroy.
        if (_data == null || !_data.IsAlive.Value) return;

        // ── Actualizar target ────────────────────────────────────────
        // Si el target actual murió o salió de rango → buscar uno nuevo.
        // La búsqueda cada frame es costosa pero con <20 minions es negligible.
        // Optimización futura: buscar solo cuando el target cambia de estado.
        if (_currentTarget == null || !IsTargetAlive())
            _currentTarget = FindBestTarget();

        // ── Máquina de estados simple ────────────────────────────────
        if (_currentTarget != null)
            HandleCombat();
        else
            WalkTowardGoal();
    }

    // ═════════════════════════════════════════════════════════════
    // COMBATE
    // ═════════════════════════════════════════════════════════════

    private void HandleCombat()
    {
        Vector3 targetPos = _currentTarget.transform.position;
        float dist = Vector3.Distance(transform.position, targetPos);

        if (dist <= attackRange)
        {
            FaceTarget(targetPos);
            if (Time.time >= _nextAttackTime)
            {
                _nextAttackTime = Time.time + attackCooldown;
                DamageTarget();
            }
        }
        else
        {
            MoveTo(targetPos);
        }
    }

    private bool IsTargetAlive()
    {
        if (_currentTarget is MinionData md) return md.IsAlive.Value;
        if (_currentTarget is TowerData td)  return td.isAlive.Value;
        if (_currentTarget is BaseData bd)   return bd.isAlive.Value;
        return false;
    }

    private void DamageTarget()
    {
        int dmg = _data.Damage;
        if (_currentTarget is MinionData md) md.TakeDamage(dmg);
        else if (_currentTarget is TowerData td) td.TakeDamageServerRpc(dmg);
        else if (_currentTarget is BaseData bd)  bd.TakeDamageServerRpc(dmg);
    }

    // ═════════════════════════════════════════════════════════════
    // MOVIMIENTO
    // ═════════════════════════════════════════════════════════════

    private void WalkTowardGoal()
    {
        MoveTo(_goalPosition);
    }

    private void MoveTo(Vector3 target)
    {
        // Ignoramos la Y del target para no volar ni hundirse.
        Vector3 flatTarget = new Vector3(target.x, transform.position.y, target.z);
        Vector3 dir        = flatTarget - transform.position;

        if (dir.sqrMagnitude < 0.01f) return; // ya estamos en el destino

        transform.position += dir.normalized * (moveSpeed * Time.deltaTime);
        transform.rotation  = Quaternion.LookRotation(dir.normalized);
    }

    private void FaceTarget(Vector3 target)
    {
        Vector3 dir = target - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.LookRotation(dir);
    }

    // ═════════════════════════════════════════════════════════════
    // DETECCIÓN DE ENEMIGOS
    // ═════════════════════════════════════════════════════════════

    // Prioridad: minions enemigos > torres enemigas > base enemiga
    private Component FindBestTarget()
    {
        int myTeam = _data.Team.Value;

        // 1. Minion enemigo más cercano en rango
        MinionData nearestMinion = null;
        float minDist = float.MaxValue;
        foreach (MinionData md in FindObjectsByType<MinionData>(FindObjectsSortMode.None))
        {
            if (md == _data || !md.IsAlive.Value || md.Team.Value == myTeam) continue;
            float d = Vector3.Distance(transform.position, md.transform.position);
            if (d > searchRadius || d >= minDist) continue;
            minDist = d; nearestMinion = md;
        }
        if (nearestMinion != null) return nearestMinion;

        // 2. Torre enemiga más cercana en rango
        TowerData nearestTower = null;
        minDist = float.MaxValue;
        foreach (TowerData td in FindObjectsByType<TowerData>(FindObjectsSortMode.None))
        {
            if (!td.isAlive.Value || td.teamId == myTeam) continue;
            float d = Vector3.Distance(transform.position, td.transform.position);
            if (d > searchRadius || d >= minDist) continue;
            minDist = d; nearestTower = td;
        }
        if (nearestTower != null) return nearestTower;

        // 3. Base enemiga en rango
        foreach (BaseData bd in FindObjectsByType<BaseData>(FindObjectsSortMode.None))
        {
            if (!bd.isAlive.Value || bd.teamId == myTeam) continue;
            float d = Vector3.Distance(transform.position, bd.transform.position);
            if (d <= searchRadius) return bd;
        }

        return null;
    }

    // ═════════════════════════════════════════════════════════════
    // GIZMOS — visualizar radios en el Editor
    // ═════════════════════════════════════════════════════════════

    private void OnDrawGizmosSelected()
    {
        // Radio de búsqueda (amarillo)
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, searchRadius);

        // Radio de ataque (rojo)
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, attackRange);

        // Línea hacia el goal (cyan)
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(transform.position, _goalPosition);
    }
}
