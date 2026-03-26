using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Controlador de movimiento del héroe — estilo MOBA (click derecho).
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: OWNERSHIP Y AUTORIDAD DEL CLIENTE
/// ═══════════════════════════════════════════════════════════════
/// Cuando el servidor spawnea este prefab con SpawnAsPlayerObject(clientId),
/// ese cliente se convierte en el "owner" (dueño) del objeto.
///
/// Propiedad clave:
///   IsOwner → true SOLO en el cliente que controla este héroe
///
/// Por eso, TODO el input se gatee con 'if (!IsOwner) return'.
/// Sin este guard, TODOS los clientes ejecutarían el mismo Update()
/// y cada uno movería el héroe con su propio input → caos.
///
/// ¿Cómo ven el movimiento los demás clientes?
/// El componente ClientNetworkTransform (en el prefab) envía la posición
/// del owner al servidor, que la distribuye al resto. Los demás clientes
/// NO ejecutan este Update(); solo reciben y aplican la posición replicada.
///
/// ═══════════════════════════════════════════════════════════════
/// MOVIMIENTO TIPO MOBA — dos modos exclusivos
/// ═══════════════════════════════════════════════════════════════
/// MODO 1 — Click derecho en TERRENO:
///   Raycast → hit en groundLayer → navegar a ese punto con MoveTowards.
///   Cancela cualquier chase activo.
///
/// MODO 2 — Click derecho en ENEMIGO (attack-move):
///   Raycast → hit en heroLayer → HeroData de equipo contrario detectado.
///   Se guarda como _chaseTarget. En cada Update():
///     · Si está en rango de ataque → dispara auto-attack
///     · Si está fuera de rango    → actualizar _targetPosition y moverse
///     · Si murió o se desconectó  → cancelar chase Y detener movimiento
/// </summary>
public class HeliController : NetworkBehaviour
{
    // ─────────────────────────────────────────────────────────────
    // Configuración en Inspector
    // ─────────────────────────────────────────────────────────────

    [Header("Movimiento")]
    [Tooltip("Velocidad de desplazamiento en unidades/segundo.")]
    [SerializeField] private float moveSpeed      = 12f;

    [Tooltip("Velocidad de rotación hacia la dirección de movimiento (Slerp).")]
    [SerializeField] private float rotationSpeed  = 8f;

    [Tooltip("Distancia en metros para considerar que llegamos al destino.")]
    [SerializeField] private float stoppingRadius = 0.2f;

    [Header("Altura de vuelo")]
    [Tooltip("Altura Y fija del helicóptero. En MOBA top-down no manejamos altitud.")]
    [SerializeField] private float hoverHeight = 5f;

    [Header("Capas de Raycast")]
    [Tooltip("Layer del terreno. El click derecho sobre esta capa mueve al jugador.")]
    [SerializeField] private LayerMask groundLayer;

    [Tooltip("Layer de los héroes. El click derecho sobre esta capa inicia un chase.")]
    [SerializeField] private LayerMask heroLayer;

    [Tooltip("Layer de los minions. El click derecho sobre esta capa también inicia un chase.")]
    [SerializeField] private LayerMask minionLayer;

    [Tooltip("Layer de torres y bases. El click derecho sobre esta capa inicia un chase.")]
    [SerializeField] private LayerMask structureLayer;

    [Header("Referencias")]
    [Tooltip("Cámara hija del prefab. Solo se activa para el owner.")]
    [SerializeField] private GameObject playerCamera;

    // ─────────────────────────────────────────────────────────────
    // Estado interno (solo el owner lo usa — no se replica)
    // ─────────────────────────────────────────────────────────────

    /// <summary>Punto destino del movimiento normal (click en terreno).</summary>
    private Vector3 _targetPosition;

    /// <summary>True mientras el héroe navega hacia _targetPosition.</summary>
    private bool _isMoving;

    /// <summary>
    /// Enemigo al que estamos persiguiendo (attack-move).
    /// Null = no estamos en modo chase.
    /// </summary>
    private NetworkObject _chaseTarget;

    // ─────────────────────────────────────────────────────────────
    // Componentes cacheados en OnNetworkSpawn (solo para el owner)
    // ─────────────────────────────────────────────────────────────

    private HeroAttack _heroAttack;
    private HeroData   _heroData;
    private Camera     _cam;

    // Rotación fija de la cámara — se captura al spawn y se reaplica cada frame.
    private Transform  _camTransform;
    private Quaternion _camFixedRotation;

    /// <summary>
    /// Cámara del owner resuelta desde el playerCamera del prefab.
    /// HeroAttack la consume para sus raycasts evitando el bug de Camera.main.
    /// </summary>
    public Camera PlayerCam => _cam;

    // ═════════════════════════════════════════════════════════════
    // NETCODE LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    public override void OnNetworkSpawn()
    {
        // ¿Por qué OnNetworkSpawn y no Start()?
        // Start() corre antes de que Netcode asigne el ownership.
        // Si usáramos Start(), IsOwner podría ser false incluso en el
        // cliente correcto. OnNetworkSpawn garantiza que IsOwner ya está seteado.

        // Activar la cámara SOLO para el owner.
        // Todos los clientes tienen una instancia de este prefab,
        // pero solo el owner necesita ver desde esta perspectiva.
        if (playerCamera != null)
            playerCamera.SetActive(IsOwner);

        // Los no-owners no necesitan nada más de este script.
        // Su posición llega via ClientNetworkTransform (replicada).
        if (!IsOwner) return;

        _heroAttack     = GetComponent<HeroAttack>();
        _heroData       = GetComponent<HeroData>();

        // Limpiar el estado de movimiento y chase cuando el héroe muere.
        // Sin esto, al respawnear el héroe seguiría persiguiendo
        // al último target que tenía antes de morir.
        _heroData.IsAlive.OnValueChanged += (_, alive) =>
        {
            if (!alive)
            {
                _chaseTarget = null;
                _isMoving    = false;
            }
        };

        // Usar la cámara hija del prefab directamente en vez de Camera.main.
        // Camera.main busca por tag "MainCamera" y retorna null si la cámara
        // del prefab no tiene ese tag — causa NullReferenceException al hacer raycast.
        _cam = playerCamera != null
            ? playerCamera.GetComponent<Camera>()
            : Camera.main;

        // Capturar la rotación inicial de la cámara (configurada en el prefab).
        // En LateUpdate la reaplica cada frame, cancelando la rotación que
        // hereda del helicóptero padre.
        if (playerCamera != null)
        {
            _camTransform     = playerCamera.transform;
            _camFixedRotation = _camTransform.rotation; // rotación mundo al momento del spawn
        }

        _targetPosition = transform.position; // empezar quietos en el spawn

        Debug.Log($"[HeliController] Owner inicializado. ClientId: {OwnerClientId}");
    }

    // ═════════════════════════════════════════════════════════════
    // LATE UPDATE — seguimiento de cámara
    // ═════════════════════════════════════════════════════════════

    private void LateUpdate()
    {
        // Reaplica la rotación fija cada frame.
        // La cámara sigue siendo hija del helicóptero (hereda la posición),
        // pero su rotación mundial queda bloqueada al valor inicial del prefab.
        if (_camTransform != null)
            _camTransform.rotation = _camFixedRotation;
    }

    // ═════════════════════════════════════════════════════════════
    // UPDATE — solo para el owner
    // ═════════════════════════════════════════════════════════════

    private void Update()
    {
        // Guard fundamental: si no soy el owner, no proceso input.
        // Esta línea es lo que separa "mi héroe" de "héroe remoto".
        if (!IsOwner) return;

        // Sin input cuando estamos muertos.
        // IsAlive.Value es un NetworkVariable: todos los clientes
        // leen el mismo valor replicado desde el servidor.
        if (_heroData != null && !_heroData.IsAlive.Value) return;

        HandleRightClick();   // detectar click → mover o atacar
        HandleChaseTarget();  // si hay chase activo: acercarse o atacar
        MoveTowardTarget();   // ejecutar el movimiento frame a frame
    }

    // ═════════════════════════════════════════════════════════════
    // CLICK DERECHO — mover o iniciar chase según qué se tocó
    // ═════════════════════════════════════════════════════════════

    private void HandleRightClick()
    {
        if (Mouse.current == null || !Mouse.current.rightButton.wasPressedThisFrame) return;

        Ray ray = _cam.ScreenPointToRay(Mouse.current.position.ReadValue());

        // ── Prioridad 1: ¿tocamos un héroe? ─────────────────────
        // Probamos heroLayer primero porque los héroes están "encima"
        // del terreno; si probáramos groundLayer primero, siempre
        // detectaríamos el terreno y nunca podríamos atacar.
        if (Physics.Raycast(ray, out RaycastHit heroHit, 100f, heroLayer))
        {
            HeroData      targetData   = heroHit.collider.GetComponent<HeroData>();
            NetworkObject targetNetObj = heroHit.collider.GetComponent<NetworkObject>();

            // Verificar que es un enemigo válido (equipo contrario, vivo)
            bool isEnemy = targetData   != null
                        && targetNetObj != null
                        && _heroData    != null
                        && targetData.Team.Value != _heroData.Team.Value
                        && targetData.IsAlive.Value;

            if (isEnemy)
            {
                // Guardar el target. HandleChaseTarget() tomará el control
                // desde el próximo frame: se acercará y atacará cuando esté en rango.
                _chaseTarget = targetNetObj;
                _isMoving    = false; // cancelar cualquier movimiento de terreno previo
                return;
            }
        }

        // ── Prioridad 2: ¿tocamos un minion? ────────────────────
        if (Physics.Raycast(ray, out RaycastHit minionHit, 100f, minionLayer))
        {
            MinionData    minionData   = minionHit.collider.GetComponent<MinionData>();
            NetworkObject minionNetObj = minionHit.collider.GetComponent<NetworkObject>();

            bool isEnemy = minionData   != null
                        && minionNetObj != null
                        && _heroData    != null
                        && minionData.Team.Value != _heroData.Team.Value
                        && minionData.IsAlive.Value;

            if (isEnemy)
            {
                _chaseTarget = minionNetObj;
                _isMoving    = false;
                return;
            }
        }

        // ── Prioridad 3: ¿tocamos una estructura (torre/base)? ──
        if (Physics.Raycast(ray, out RaycastHit structureHit, 100f, structureLayer))
        {
            NetworkObject structureNetObj = structureHit.collider.GetComponent<NetworkObject>();
            TowerData     towerData       = structureHit.collider.GetComponent<TowerData>();
            BaseData      baseData        = structureHit.collider.GetComponent<BaseData>();

            int structureTeam = towerData != null ? towerData.teamId : (baseData != null ? baseData.teamId : -1);
            bool isAlive      = towerData != null ? towerData.isAlive.Value : (baseData != null ? baseData.isAlive.Value : false);

            bool isEnemy = structureNetObj != null
                        && _heroData      != null
                        && structureTeam  != _heroData.Team.Value
                        && isAlive;

            if (isEnemy)
            {
                _chaseTarget = structureNetObj;
                _isMoving    = false;
                return;
            }
        }

        // ── Prioridad 4: ¿tocamos el terreno? ───────────────────
        if (Physics.Raycast(ray, out RaycastHit groundHit, 100f, groundLayer))
        {
            // Cancelar chase: el jugador eligió ir a otro lugar.
            _chaseTarget = null;

            // Mantener la altura de vuelo fija (Y = hoverHeight).
            // Solo cambiamos X y Z según el punto del click.
            _targetPosition = new Vector3(groundHit.point.x, hoverHeight, groundHit.point.z);
            _isMoving       = true;
        }
    }

    // ═════════════════════════════════════════════════════════════
    // CHASE TARGET — attack-move: perseguir y atacar al enemigo
    // ═════════════════════════════════════════════════════════════

    private void HandleChaseTarget()
    {
        // Sin chase activo → nada que hacer
        if (_chaseTarget == null) return;

        // ── Cancelar si el target desapareció de la red ──────────
        // IsSpawned = false cuando Netcode hizo Despawn() del objeto
        // (por ejemplo, al desconectarse el cliente o al morir y destruirse).
        if (!_chaseTarget.IsSpawned)
        {
            _chaseTarget = null;
            _isMoving    = false; // detener: ya no hay destino válido
            return;
        }

        // ── Cancelar si el target está muerto ────────────────────
        // IHasHealth lo implementan héroes, minions, torres y bases.
        IHasHealth targetHealth = _chaseTarget.GetComponent<IHasHealth>();
        if (targetHealth != null && !targetHealth.Alive)
        {
            _chaseTarget = null;
            _isMoving    = false;
            return;
        }

        float distance = Vector3.Distance(transform.position, _chaseTarget.transform.position);

        if (distance <= _heroAttack.AutoAttackRange)
        {
            // ── En rango: orientarse y atacar ────────────────────
            // Nos detenemos y atacamos. TryAutoAttack() respeta el cooldown
            // internamente, así que aunque se llame cada frame, solo
            // dispara un RPC cuando el cooldown está listo.
            _isMoving = false;
            _heroAttack.TryAutoAttack(_chaseTarget.NetworkObjectId);

            // Rotar hacia el enemigo mientras atacamos.
            // MoveTowardTarget() solo rota si _isMoving = true,
            // así que lo hacemos aquí directamente.
            Vector3 toTarget = _chaseTarget.transform.position - transform.position;
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.LookRotation(toTarget);
        }
        else
        {
            // ── Fuera de rango: perseguir ─────────────────────────
            // Actualizamos _targetPosition CADA FRAME con la posición
            // actual del enemigo. Esto hace que el héroe "siga" al
            // target incluso si se mueve, como en LoL/Dota.
            _targetPosition = new Vector3(
                _chaseTarget.transform.position.x,
                hoverHeight,
                _chaseTarget.transform.position.z
            );
            _isMoving = true;
            // MoveTowardTarget() ejecutará el desplazamiento en este mismo frame.
        }
    }

    // ═════════════════════════════════════════════════════════════
    // MOVIMIENTO — MoveTowards frame a frame
    // ═════════════════════════════════════════════════════════════

    private void MoveTowardTarget()
    {
        if (!_isMoving) return;

        // Vector3.MoveTowards mueve el transform exactamente moveSpeed*deltaTime
        // unidades hacia _targetPosition, sin pasarse de largo.
        // Es más simple y predecible que Lerp para click-to-move.
        transform.position = Vector3.MoveTowards(
            transform.position,
            _targetPosition,
            moveSpeed * Time.deltaTime
        );

        // Rotar suavemente hacia la dirección de movimiento.
        // Ignoramos Y para que el helicóptero no "se incline" hacia arriba/abajo.
        Vector3 direction = _targetPosition - transform.position;
        direction.y = 0f;

        if (direction.sqrMagnitude > 0.01f) // evitar girar cuando estamos quietos
            transform.rotation = Quaternion.LookRotation(direction);

        // Detener cuando llegamos al destino (dentro del radio de tolerancia).
        if (Vector3.Distance(transform.position, _targetPosition) < stoppingRadius)
            _isMoving = false;
    }
}
