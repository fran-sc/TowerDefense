using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Controlador de movimiento del jugador — estilo MOBA (click derecho).
/// 
/// ═══════════════════════════════════════════════════════════════
/// CÓMO CREAR ESTE SCRIPT PASO A PASO
/// ═══════════════════════════════════════════════════════════════
/// 1. En Unity: Assets → Create → C# Script
/// 2. Nombrarlo "PlayerMovement"
/// 3. Abrir en Visual Studio o VS Code
/// 4. Borrar el contenido y pegar este código
/// 5. Guardar el archivo (Ctrl+S)
/// 
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: OWNERSHIP Y AUTORIDAD DEL CLIENTE
/// ═══════════════════════════════════════════════════════════════
/// En un juego multiplayer, cada jugador controla SU propio personaje.
/// Pero en Unity, TODOS los clientes tienen una copia de TODOS los objetos.
/// 
/// ¿Cómo sabe Unity cuál personaje es "el mío"?
/// → Mediante el concepto de OWNERSHIP (dueño).
/// 
/// Cuando el servidor spawnea un prefab con SpawnAsPlayerObject(clientId),
/// ese cliente se convierte en el "owner" del objeto.
/// 
/// Propiedad clave de Netcode:
///   IsOwner → true SOLO en el cliente que controla este objeto
/// 
/// Por eso, TODO el código de input usa 'if (!IsOwner) return'.
/// Sin este guard, TODOS los clientes moverían el mismo objeto
/// con su propio mouse → caos total.
/// 
/// ═══════════════════════════════════════════════════════════════
/// ¿CÓMO VEN EL MOVIMIENTO LOS DEMÁS JUGADORES?
/// ═══════════════════════════════════════════════════════════════
/// El componente ClientNetworkTransform (en el prefab) se encarga de:
///   1. El owner mueve su objeto localmente (este script)
///   2. ClientNetworkTransform envía la posición al servidor
///   3. El servidor distribuye la posición a los demás clientes
///   4. Los demás clientes ven el objeto moverse sin ejecutar este código
/// 
/// ═══════════════════════════════════════════════════════════════
/// MECÁNICA: CLICK-TO-MOVE
/// ═══════════════════════════════════════════════════════════════
/// Estilo de control usado en LOL, Dota, Diablo, etc.
///   1. El jugador hace click derecho en el terreno
///   2. Un Raycast detecta DÓNDE hizo click
///   3. Se guarda ese punto como destino
///   4. Cada frame, el personaje se mueve hacia ese destino
///   5. Al llegar, se detiene
/// </summary>
public class PlayerMovement : NetworkBehaviour
{
    // ─────────────────────────────────────────────────────────────
    // CONFIGURACIÓN EN INSPECTOR
    // ─────────────────────────────────────────────────────────────
    // Estas variables aparecen en el Inspector de Unity.
    // [SerializeField] las hace editables aunque sean private.
    // [Tooltip] muestra ayuda al pasar el mouse sobre ellas.
    // ─────────────────────────────────────────────────────────────

    [Header("Movimiento")]
    [Tooltip("Velocidad de desplazamiento en unidades por segundo.")]
    [SerializeField] private float moveSpeed = 12f;
    
    [Tooltip("Distancia mínima al destino para considerar que llegamos.")]
    [SerializeField] private float stoppingRadius = 0.2f;

    [Header("Altura de vuelo")]
    [Tooltip("Altura Y fija del helicóptero. Mantiene el objeto a esta altura.")]
    [SerializeField] private float hoverHeight = 5f;

    [Header("Capas de Raycast")]
    [Tooltip("Layer del terreno. Solo detectamos clicks en esta capa.")]
    [SerializeField] private LayerMask groundLayer;

    [Header("Referencias")]
    [Tooltip("Cámara hija del prefab. Solo se activa para el owner.")]
    [SerializeField] private GameObject playerCamera;

    // ─────────────────────────────────────────────────────────────
    // ESTADO INTERNO
    // ─────────────────────────────────────────────────────────────
    // Variables privadas que controlan el comportamiento.
    // Solo el owner las usa — no se replican por la red.
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Punto destino hacia donde nos movemos.
    /// Se actualiza cada vez que el jugador hace click.
    /// </summary>
    private Vector3 _targetPosition;

    /// <summary>
    /// ¿Estamos actualmente en movimiento?
    /// True = avanzando hacia _targetPosition.
    /// False = quietos, esperando un click.
    /// </summary>
    private bool _isMoving;

    /// <summary>
    /// Referencia a la cámara del jugador (cacheada para eficiencia).
    /// </summary>
    private Camera _cam;

    /// <summary>
    /// Transform de la cámara para fijar su rotación.
    /// </summary>
    private Transform _camTransform;

    /// <summary>
    /// Rotación fija de la cámara capturada al iniciar.
    /// </summary>
    private Quaternion _camFixedRotation;

    // ═════════════════════════════════════════════════════════════
    // CICLO DE VIDA DE NETCODE
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Se ejecuta cuando el objeto es spawneado en la red.
    /// 
    /// ¿POR QUÉ USAR OnNetworkSpawn() EN VEZ DE Start()?
    /// Start() se ejecuta ANTES de que Netcode asigne el ownership.
    /// Si usáramos Start(), IsOwner podría ser false incluso para
    /// el cliente correcto. OnNetworkSpawn() garantiza que
    /// IsOwner ya tiene el valor correcto.
    /// </summary>
    public override void OnNetworkSpawn()
    {
        // ── PASO 1: Activar la cámara solo para el owner ─────────
        // Todos los clientes tienen una copia de este prefab,
        // pero solo el owner necesita VER desde esta cámara.
        // Los demás clientes usan su propia cámara.
        if (playerCamera != null)
            playerCamera.SetActive(IsOwner);

        // ── PASO 2: Si no soy el owner, salir ────────────────────
        // Los no-owners no necesitan ejecutar nada más.
        // Su posición llega automáticamente via ClientNetworkTransform.
        if (!IsOwner) return;

        // ── PASO 3: Cachear referencias ──────────────────────────
        // Obtener la cámara UNA vez aquí es más eficiente que
        // buscarla cada frame en Update().
        _cam = playerCamera != null
            ? playerCamera.GetComponent<Camera>()
            : Camera.main;

        // ── PASO 4: Fijar rotación de la cámara ──────────────────
        // Capturamos la rotación inicial de la cámara.
        // La cámara es hija del jugador, pero no queremos que
        // rote cuando el jugador rota. En LateUpdate() la fijamos.
        if (playerCamera != null)
        {
            _camTransform = playerCamera.transform;
            _camFixedRotation = _camTransform.rotation;
        }

        // ── PASO 5: Inicializar posición de destino ──────────────
        // Empezamos quietos: el destino es donde ya estamos.
        _targetPosition = transform.position;

        Debug.Log($"[PlayerMovement] Owner inicializado. ClientId: {OwnerClientId}");
    }

    // ═════════════════════════════════════════════════════════════
    // UPDATE — SE EJECUTA CADA FRAME
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Unity llama Update() cada frame (60+ veces por segundo).
    /// Aquí procesamos el input del jugador y ejecutamos el movimiento.
    /// </summary>
    private void Update()
    {
        // ── GUARD: Solo el owner procesa input ───────────────────
        // Esta línea es FUNDAMENTAL en cualquier script de Netcode.
        // Sin ella, todos los clientes ejecutarían este código
        // y cada uno movería el objeto con su propio mouse.
        if (!IsOwner) return;

        // Procesar click derecho del mouse
        HandleRightClick();

        // Mover hacia el destino si estamos en movimiento
        MoveTowardTarget();
    }

    /// <summary>
    /// LateUpdate se ejecuta DESPUÉS de todos los Update().
    /// Lo usamos para fijar la rotación de la cámara.
    /// </summary>
    private void LateUpdate()
    {
        // Reaplica la rotación fija cada frame.
        // La cámara sigue siendo hija del jugador (hereda la posición),
        // pero su rotación mundial queda bloqueada al valor inicial.
        if (_camTransform != null)
            _camTransform.rotation = _camFixedRotation;
    }

    // ═════════════════════════════════════════════════════════════
    // CLICK DERECHO — DETECTAR DESTINO
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Detecta si el jugador hizo click derecho en el terreno.
    /// Si lo hizo, guarda ese punto como nuevo destino.
    /// 
    /// RAYCAST EXPLICADO:
    /// Un Raycast es como disparar un "rayo láser invisible" desde
    /// un punto en una dirección. Si el rayo toca algo, nos dice
    /// QUÉ tocó y DÓNDE lo tocó.
    /// 
    /// En este caso:
    ///   · Origen: la cámara
    ///   · Dirección: hacia donde apunta el mouse en la pantalla
    ///   · Detectamos: solo objetos en groundLayer (el terreno)
    /// </summary>
    private void HandleRightClick()
    {
        // ── ¿Se presionó click derecho este frame? ───────────────
        // Usamos el nuevo Input System en lugar del viejo UnityEngine.Input
        // Mouse.current accede al mouse activo
        // rightButton.wasPressedThisFrame = true solo el frame que se presionó
        if (Mouse.current == null || !Mouse.current.rightButton.wasPressedThisFrame) return;

        // ── Crear el rayo desde la cámara hacia el mouse ─────────
        // ScreenPointToRay convierte la posición 2D del mouse
        // en un rayo 3D que sale de la cámara.
        Vector2 mousePos = Mouse.current.position.ReadValue();
        Ray ray = _cam.ScreenPointToRay(mousePos);

        // ── Lanzar el Raycast ────────────────────────────────────
        // Physics.Raycast retorna true si el rayo tocó algo.
        // Los parámetros son:
        //   · ray: el rayo que lanzamos
        //   · out hit: información de lo que tocamos
        //   · 100f: distancia máxima del rayo (100 metros)
        //   · groundLayer: solo detectar objetos en esta capa
        if (Physics.Raycast(ray, out RaycastHit hit, 100f, groundLayer))
        {
            // ── Guardar el punto de destino ──────────────────────
            // hit.point es la posición exacta donde el rayo tocó el terreno.
            // Mantenemos la altura fija (hoverHeight) porque nuestro
            // helicóptero vuela a una altura constante.
            _targetPosition = new Vector3(
                hit.point.x,      // posición X del click
                hoverHeight,      // altura fija
                hit.point.z       // posición Z del click
            );

            // Activar el movimiento
            _isMoving = true;

            Debug.Log($"[PlayerMovement] Nuevo destino: {_targetPosition}");
        }
    }

    // ═════════════════════════════════════════════════════════════
    // MOVIMIENTO — AVANZAR HACIA EL DESTINO
    // ═══════════════════════════════════════════════════════════════

    /// <summary>
    /// Mueve al jugador hacia _targetPosition cada frame.
    /// Usa Vector3.MoveTowards para un movimiento suave y preciso.
    /// 
    /// ¿POR QUÉ MoveTowards EN VEZ DE LERP?
    /// · MoveTowards: velocidad CONSTANTE, ideal para click-to-move
    /// · Lerp: velocidad DECRECE al acercarse, se siente "suave" pero impreciso
    /// 
    /// ¿POR QUÉ MULTIPLICAR POR Time.deltaTime?
    /// Time.deltaTime = tiempo transcurrido desde el último frame.
    /// Si el juego corre a 60 FPS: deltaTime ≈ 0.016 segundos
    /// Si el juego corre a 30 FPS: deltaTime ≈ 0.033 segundos
    /// 
    /// Sin deltaTime, el movimiento dependería de los FPS:
    ///   60 FPS → 60 movimientos por segundo → muy rápido
    ///   30 FPS → 30 movimientos por segundo → lento
    /// 
    /// Con deltaTime, el movimiento es CONSISTENTE sin importar los FPS.
    /// </summary>
    private void MoveTowardTarget()
    {
        // Si no estamos en movimiento, no hacer nada
        if (!_isMoving) return;

        // ── Mover hacia el destino ───────────────────────────────
        // MoveTowards mueve de A hacia B a velocidad constante.
        // Nunca se "pasa de largo" del destino.
        transform.position = Vector3.MoveTowards(
            transform.position,              // posición actual
            _targetPosition,                 // destino
            moveSpeed * Time.deltaTime       // distancia a recorrer este frame
        );

        // ── Rotar hacia la dirección de movimiento ───────────────
        // Calculamos la dirección hacia el destino.
        // Ignoramos Y para que el helicóptero no "mire hacia arriba/abajo".
        Vector3 direction = _targetPosition - transform.position;
        direction.y = 0f;

        // Solo rotar si hay dirección significativa.
        // sqrMagnitude > 0.01f evita rotaciones erráticas cuando
        // estamos muy cerca del destino.
        if (direction.sqrMagnitude > 0.01f)
        {
            // LookRotation crea una rotación que "mira hacia" una dirección
            transform.rotation = Quaternion.LookRotation(direction);
        }

        // ── Detectar si llegamos al destino ──────────────────────
        // Comparamos la distancia actual con el radio de parada.
        // Si estamos dentro del radio, dejamos de movernos.
        float distanceToTarget = Vector3.Distance(transform.position, _targetPosition);

        if (distanceToTarget < stoppingRadius)
        {
            _isMoving = false;
            Debug.Log("[PlayerMovement] Llegamos al destino.");
        }
    }
}
