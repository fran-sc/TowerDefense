using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Habilidades de combate del héroe: auto-attack, cohete (Q) y ataque aéreo (W).
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: ServerRpc — el cliente le pide algo al servidor
/// ═══════════════════════════════════════════════════════════════
/// Un ServerRpc es un método que el CLIENTE llama, pero que se
/// EJECUTA en el SERVIDOR. Es el mecanismo para que el jugador
/// realice acciones que afectan el estado del juego.
///
/// Reglas de los ServerRpc:
///   1. El nombre DEBE terminar en "ServerRpc"
///   2. El atributo [ServerRpc] es obligatorio
///   3. Los parámetros deben ser tipos serializables (int, float, Vector3, ulong…)
///      — NO se pueden pasar GameObjects, MonoBehaviours ni referencias de clase
///   4. [ServerRpc(RequireOwnership = true)] (default): solo el owner puede llamarlo
///      [ServerRpc(RequireOwnership = false)]: cualquier cliente puede llamarlo
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: ClientRpc — el servidor avisa a todos
/// ═══════════════════════════════════════════════════════════════
/// Un ClientRpc es el opuesto: el SERVIDOR lo llama y se ejecuta
/// en TODOS los clientes (incluido el host como cliente).
/// Úsalo para efectos visuales y de audio que todos deben ver.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: NetworkObjectId para referenciar targets
/// ═══════════════════════════════════════════════════════════════
/// En la red NO podemos pasar referencias a GameObjects por RPC.
/// En su lugar, usamos el NetworkObjectId (ulong) — un identificador
/// único que Netcode asigna a cada NetworkObject al spawnearse.
/// El servidor recupera el objeto con SpawnManager.SpawnedObjects[id].
///
/// ═══════════════════════════════════════════════════════════════
/// RESPONSABILIDADES DE ESTE SCRIPT VS HeliController
/// ═══════════════════════════════════════════════════════════════
/// HeliController detecta el click derecho y decide:
///   → Click en terreno → movimiento (HeliController lo maneja)
///   → Click en enemigo → llama TryAutoAttack() de este script
/// Este script NO detecta clicks: solo recibe la orden y la ejecuta.
/// Q y W sí los detecta este script directamente (teclas del teclado).
/// </summary>
public class HeroAttack : NetworkBehaviour
{
    // ─────────────────────────────────────────────────────────────
    // Configuración en Inspector
    // ─────────────────────────────────────────────────────────────

    [Header("Efectos visuales del auto-attack")]
    [Tooltip("ParticleSystem hijo del helicóptero que se reproduce al atacar (visible para todos). " +
             "Asignar 'EnemyShootEffect' o cualquier partícula de disparo del prefab.")]
    [SerializeField] private ParticleSystem attackParticle;

    [Header("Auto-attack")]
    [Tooltip("Distancia máxima en metros para poder atacar.")]
    [SerializeField] private float autoAttackRange    = 15f;

    [Tooltip("Segundos entre ataques consecutivos.")]
    [SerializeField] private float autoAttackCooldown = 1f;

    [Tooltip("Daño base. Se escala con el nivel del héroe.")]
    [SerializeField] private int   autoAttackDamage   = 20;

    [Tooltip("XP que gana el atacante si el auto-attack mata al enemigo.")]
    [SerializeField] private int   autoAttackXPReward = 30;

    [Header("Q — Cohete")]
    [SerializeField] private GameObject rocketPrefab;
    [SerializeField] private Transform  shootPoint;
    [Tooltip("Segundos de cooldown entre cohetes.")]
    [SerializeField] private float      rocketCooldown = 3f;

    [Header("W — Ataque aéreo")]
    [Tooltip("Radio del área de daño en metros.")]
    [SerializeField] private float airStrikeRadius   = 8f;

    [Tooltip("Segundos entre el indicador visual y el impacto real.")]
    [SerializeField] private float airStrikeDelay    = 1.5f;

    [Tooltip("Daño base a cada enemigo en el área. Se escala con nivel.")]
    [SerializeField] private int   airStrikeDamage   = 60;

    [Tooltip("XP por cada enemigo que el W mate.")]
    [SerializeField] private int   airStrikeXPReward = 50;

    [Tooltip("Segundos de cooldown entre usos del W.")]
    [SerializeField] private float airStrikeCooldown = 12f;

    // ─────────────────────────────────────────────────────────────
    // Cooldowns locales
    //
    // ¿Por qué float local y no NetworkVariable?
    // Los cooldowns son estado PRIVADO del jugador. Solo el owner
    // necesita saber cuándo puede volver a usar una habilidad.
    // Usar NetworkVariable para esto consumiría ancho de banda
    // innecesariamente y no aporta nada a la sincronización.
    // ─────────────────────────────────────────────────────────────

    private float _nextAutoAttack;
    private float _nextRocket;
    private float _nextAirStrike;

    private HeroData       _heroData;
    private HeliController _heliController;

    // ─────────────────────────────────────────────────────────────
    // Propiedad pública — leída por HeliController para el chase
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// HeliController necesita saber el rango de ataque para decidir
    /// cuándo está suficientemente cerca del target antes de atacar.
    /// Exponemos el valor como propiedad para no duplicarlo.
    /// </summary>
    public float AutoAttackRange => autoAttackRange;

    // ═════════════════════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    public override void OnNetworkSpawn()
    {
        // Solo el owner necesita leer input y trackear cooldowns.
        // Los no-owners no ejecutan nada de este script.
        if (!IsOwner) return;

        _heroData       = GetComponent<HeroData>();
        _heliController = GetComponent<HeliController>();
    }

    private void Update()
    {
        if (!IsOwner) return;

        // Sin input cuando estamos muertos.
        // IsAlive es un NetworkVariable replicado por el servidor.
        if (!_heroData.IsAlive.Value) return;

        // El auto-attack NO se detecta aquí: HeliController centraliza
        // el click derecho y llama TryAutoAttack() cuando corresponde.
        // Ver HeliController.HandleRightClick() y HandleChaseTarget().
        HandleRocket();
        HandleAirStrike();
    }

    // ═════════════════════════════════════════════════════════════
    // AUTO-ATTACK — llamado por HeliController
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// HeliController llama este método cuando detecta que el chase target
    /// está en rango. Devuelve true si el ataque se ejecutó, false si el
    /// cooldown no estaba listo (HeliController puede ignorar el retorno
    /// o usarlo para mostrar feedback visual al jugador).
    /// </summary>
    public bool TryAutoAttack(ulong targetId)
    {
        // Cooldown local: no mandamos el RPC si no podemos atacar todavía.
        // Esto ahorra tráfico de red (no enviamos RPCs al servidor en vano).
        if (Time.time < _nextAutoAttack) return false;

        _nextAutoAttack = Time.time + autoAttackCooldown;

        // Enviamos el NetworkObjectId del target, nunca una referencia directa.
        // El servidor recupera el objeto con SpawnManager.SpawnedObjects[targetId].
        AutoAttackServerRpc(targetId);
        return true;
    }

    /// <summary>
    /// Se ejecuta en el SERVIDOR cuando el cliente llama AutoAttackServerRpc().
    /// Valida que el target existe y está vivo, aplica daño y otorga XP si murió.
    ///
    /// [ServerRpc] con RequireOwnership = true (default):
    ///   Solo el owner de este héroe puede invocar este método.
    ///   Si un cliente intentara llamar el ServerRpc de un héroe ajeno,
    ///   Netcode lo rechaza automáticamente.
    /// </summary>
    [ServerRpc]
    private void AutoAttackServerRpc(ulong targetId)
    {
        // Recuperar el target por su ID en el servidor.
        // TryGetValue es seguro: devuelve false si el objeto ya no existe
        // (por ejemplo, si el enemigo murió en el instante del RPC).
        if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(targetId, out var targetNetObj))
            return;

        HeroData   heroTarget      = targetNetObj.GetComponent<HeroData>();
        MinionData minionTarget    = targetNetObj.GetComponent<MinionData>();
        TowerData  towerTarget     = targetNetObj.GetComponent<TowerData>();
        BaseData   baseTarget      = targetNetObj.GetComponent<BaseData>();

        // Verificar que es un target válido y está vivo
        IHasHealth hasHealth = targetNetObj.GetComponent<IHasHealth>();
        if (hasHealth == null || !hasHealth.Alive) return;

        int level  = GetComponent<HeroData>().Level.Value;
        int damage = autoAttackDamage + (level - 1) * 5;

        bool wasAlive = hasHealth.Alive;

        if (heroTarget != null)
        {
            heroTarget.TakeDamage(damage);
            if (wasAlive && !heroTarget.IsAlive.Value)
                GetComponent<HeroData>().GainXP(autoAttackXPReward);
        }
        else if (minionTarget != null)
        {
            minionTarget.TakeDamage(damage);
            if (wasAlive && !minionTarget.IsAlive.Value)
                GetComponent<HeroData>().GainXP(autoAttackXPReward);
        }
        else if (towerTarget != null)
            towerTarget.TakeDamageServerRpc(damage);
        else if (baseTarget != null)
            baseTarget.TakeDamageServerRpc(damage);

        // Animación/partícula del atacante visible para TODOS los clientes.
        // Como este ClientRpc está en el NetworkObject del atacante, se ejecuta
        // en la copia del atacante en cada cliente → todos ven el efecto en el héroe correcto.
        ShowAttackFxClientRpc();

        // Efecto visual de impacto en TODOS los clientes.
        ShowHitEffectClientRpc(targetNetObj.transform.position);
    }

    // ═════════════════════════════════════════════════════════════
    // Q — COHETE DIRECTO HACIA EL MOUSE
    // ═════════════════════════════════════════════════════════════

    private void HandleRocket()
    {
        if (Keyboard.current == null || !Keyboard.current.qKey.wasPressedThisFrame) return;
        if (Time.time < _nextRocket) return;

        _nextRocket = Time.time + rocketCooldown;

        // Calcular la dirección hacia el punto del mouse en el mundo.
        // Physics.Raycast nos da el punto 3D; calculamos el vector desde
        // el shootPoint hasta ese punto y lo normalizamos.
        Ray ray = _heliController.PlayerCam.ScreenPointToRay(Mouse.current.position.ReadValue());
        Vector3 direction;

        if (Physics.Raycast(ray, out RaycastHit hit))
            direction = (hit.point - shootPoint.position).normalized;
        else
            // Si el raycast no impacta nada (raro), usar la dirección de la cámara
            direction = new Vector3(ray.direction.x, 0f, ray.direction.z).normalized;

        // Rotar el helicóptero hacia la dirección del disparo (instantáneo, estilo MOBA).
        // Aplanamos Y para que el helicóptero no se incline hacia el suelo.
        Vector3 flatDir = new Vector3(direction.x, 0f, direction.z);
        if (flatDir.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.LookRotation(flatDir);

        // Enviar posición y dirección al servidor.
        // ¿Por qué enviar la posición del cliente en vez de leerla en el servidor?
        // El servidor tiene la posición replicada del héroe, pero puede haber
        // un pequeño lag. Enviar la posición local del cliente es más preciso.
        FireRocketServerRpc(shootPoint.position, direction);
    }

    /// <summary>
    /// El servidor instancia el proyectil y lo spawnea en la red.
    /// Todos los clientes ven el cohete aparecer y moverse
    /// gracias al NetworkTransform del prefab del cohete.
    /// </summary>
    [ServerRpc]
    private void FireRocketServerRpc(Vector3 origin, Vector3 direction)
    {
        // ── POOL: obtener cohete del pool en vez de Instantiate ──────
        if (NetworkObjectPool.Instance == null)
        {
            Debug.LogError("[HeroAttack] NetworkObjectPool.Instance es null. " +
                "Asegúrate de tener un GameObject con el componente NetworkObjectPool en la escena.");
            return;
        }
        GameObject rocket = NetworkObjectPool.Instance.Get(
            rocketPrefab, origin, Quaternion.LookRotation(direction));

        // Initialize() ANTES de Spawn(): configuramos el proyectil con los datos
        // del dueño (equipo, nivel) antes de que Netcode lo replique.
        // Si lo hiciéramos después de Spawn(), los clientes podrían recibir
        // el objeto antes de que esté configurado.
        RocketProjectile proj = rocket.GetComponent<RocketProjectile>();
        proj.Initialize(OwnerClientId, GetComponent<HeroData>().Team.Value, GetComponent<HeroData>().Level.Value);

        // Spawn() sin owner específico → el servidor es el dueño del proyectil.
        // NetworkTransform (en el prefab) sincronizará su movimiento.
        rocket.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
    }

    // ═════════════════════════════════════════════════════════════
    // W — ATAQUE AÉREO EN ÁREA (patrón en dos fases)
    // ═════════════════════════════════════════════════════════════

    private void HandleAirStrike()
    {
        if (Keyboard.current == null || !Keyboard.current.wKey.wasPressedThisFrame) return;
        if (Time.time < _nextAirStrike) return;

        _nextAirStrike = Time.time + airStrikeCooldown;

        // Obtener la posición del mouse en el mundo (centro del ataque).
        Ray ray = _heliController.PlayerCam.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (!Physics.Raycast(ray, out RaycastHit hit)) return;

        RequestAirStrikeServerRpc(hit.point);
    }

    /// <summary>
    /// Patrón de dos fases:
    ///
    /// FASE 1 (inmediata): ClientRpc muestra el indicador de área en TODOS los clientes.
    ///   Esto da tiempo de reacción al enemigo, exactamente como en LoL.
    ///   El indicador es visual puro: no afecta el juego todavía.
    ///
    /// FASE 2 (después del delay): el servidor aplica daño AoE con OverlapSphere.
    ///   Solo el servidor detecta los hits; los clientes solo ven los efectos
    ///   via PlayAirStrikeExplosionClientRpc.
    /// </summary>
    [ServerRpc]
    private void RequestAirStrikeServerRpc(Vector3 center)
    {
        // Fase 1: mostrar indicador AHORA en todos los clientes
        ShowAirStrikeIndicatorClientRpc(center, airStrikeRadius, airStrikeDelay);

        // Fase 2: esperar y luego golpear
        StartCoroutine(ExecuteAirStrike(center));
    }

    private IEnumerator ExecuteAirStrike(Vector3 center)
    {
        // Esperamos el delay (durante este tiempo los enemigos pueden esquivar)
        yield return new WaitForSeconds(airStrikeDelay);

        int ownerTeam = GetComponent<HeroData>().Team.Value;
        int level     = GetComponent<HeroData>().Level.Value;
        int damage    = airStrikeDamage + (level - 1) * 15;

        // OverlapSphere devuelve todos los Colliders en el radio.
        // Solo el servidor ejecuta esto → solo el servidor aplica daño.
        // Afecta tanto a héroes (HeroData) como a minions (MinionData).
        Collider[] hits = Physics.OverlapSphere(center, airStrikeRadius);
        foreach (Collider col in hits)
        {
            HeroData   heroTarget   = col.GetComponent<HeroData>();
            MinionData minionTarget = col.GetComponent<MinionData>();
            TowerData  towerTarget  = col.GetComponent<TowerData>();
            BaseData   baseTarget   = col.GetComponent<BaseData>();

            IHasHealth hasHealth = col.GetComponent<IHasHealth>();
            if (hasHealth == null || !hasHealth.Alive) continue;

            // Determinar equipo del target
            int targetTeam = heroTarget   != null ? heroTarget.Team.Value
                           : minionTarget != null ? minionTarget.Team.Value
                           : towerTarget  != null ? towerTarget.teamId
                           : baseTarget   != null ? baseTarget.teamId
                           : -1;
            if (targetTeam == ownerTeam || targetTeam == -1) continue;

            if (heroTarget != null)
            {
                heroTarget.TakeDamage(damage);
                if (!heroTarget.IsAlive.Value) GetComponent<HeroData>().GainXP(airStrikeXPReward);
            }
            else if (minionTarget != null)
            {
                minionTarget.TakeDamage(damage);
                if (!minionTarget.IsAlive.Value) GetComponent<HeroData>().GainXP(airStrikeXPReward);
            }
            else if (towerTarget != null)
                towerTarget.TakeDamageServerRpc(damage);
            else if (baseTarget != null)
                baseTarget.TakeDamageServerRpc(damage);
        }

        // Fase 2 finalizada: notificar a todos el efecto de explosión
        PlayAirStrikeExplosionClientRpc(center);
    }

    // ═════════════════════════════════════════════════════════════
    // ClientRpcs — efectos visuales en todos los clientes
    //
    // Estos métodos NO afectan el estado del juego. Solo son feedback
    // visual/sonoro. Por eso pueden correr en todos los clientes sin
    // riesgo de desincronización del estado.
    //
    // Los efectos se crean con primitivas de Unity (Cylinder, Sphere)
    // para no depender de prefabs externos. Son objetos locales sin
    // NetworkObject → cada cliente los crea y destruye independientemente.
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Animación y partícula del auto-attack, visible para todos los clientes.
    /// Se ejecuta en el NetworkObject del ATACANTE → todos ven el efecto en el héroe correcto.
    /// </summary>
    [ClientRpc]
    private void ShowAttackFxClientRpc()
    {
        attackParticle?.Play();
    }

    /// <summary>
    /// Muestra el indicador de área (círculo rojo semi-transparente) en el suelo.
    /// Se ejecuta en TODOS los clientes. Así tanto el atacante como el defensor ven el aviso.
    /// Usa un Cylinder aplanado con material transparente. Se destruye después de 'duration' segundos.
    /// </summary>
    [ClientRpc]
    private void ShowAirStrikeIndicatorClientRpc(Vector3 center, float radius, float duration)
    {
        StartCoroutine(AirStrikeIndicatorCoroutine(center, radius, duration));
    }

    private IEnumerator AirStrikeIndicatorCoroutine(Vector3 center, float radius, float duration)
    {
        // ── Crear cilindro plano como indicador de área ──────────
        GameObject indicator = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        indicator.name = "AirStrikeIndicator";

        // Quitar el collider: es puramente visual, no queremos que interfiera
        // con raycasts ni con la física del juego.
        Destroy(indicator.GetComponent<Collider>());

        // Posicionar ligeramente sobre el suelo para evitar z-fighting.
        indicator.transform.position = center + Vector3.up * 0.15f;

        // El Cylinder de Unity tiene diámetro = 1 unidad por defecto.
        // Para que cubra el radio correcto: scale X y Z = diámetro = radius * 2.
        // Y lo aplanamos en Y para que sea una "moneda" plana.
        float diameter = radius * 2f;
        indicator.transform.localScale = new Vector3(diameter, 0.02f, diameter);

        // ── Material semi-transparente ──────────────────────────
        // Usamos el shader "Sprites/Default" porque soporta transparencia
        // nativamente en URP sin necesidad de configurar Surface Type.
        Renderer rend = indicator.GetComponent<Renderer>();
        Material mat  = new Material(Shader.Find("Sprites/Default"));
        mat.color     = new Color(1f, 0f, 0f, 0.25f); // rojo, 25% opacidad
        rend.material = mat;

        // ── Animación: pulsación durante la duración ────────────
        // El indicador pulsa suavemente para que sea más visible.
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            // Pulsar la opacidad entre 0.15 y 0.35 usando un seno
            float alpha = 0.25f + Mathf.Sin(elapsed * 6f) * 0.1f;
            mat.color = new Color(1f, 0f, 0f, alpha);
            yield return null;
        }

        Destroy(indicator);
    }

    /// <summary>
    /// Efecto visual de explosión al impactar el ataque aéreo.
    /// Crea una esfera naranja que se expande rápidamente y se desvanece.
    /// Es un objeto local sin NetworkObject — puramente cosmético.
    /// </summary>
    [ClientRpc]
    private void PlayAirStrikeExplosionClientRpc(Vector3 center)
    {
        StartCoroutine(AirStrikeExplosionCoroutine(center));
    }

    private IEnumerator AirStrikeExplosionCoroutine(Vector3 center)
    {
        // ── Crear esfera de explosión ───────────────────────────
        GameObject explosion = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        explosion.name = "AirStrikeExplosion";
        Destroy(explosion.GetComponent<Collider>());
        explosion.transform.position = center + Vector3.up * 0.5f;

        Renderer rend = explosion.GetComponent<Renderer>();
        Material mat  = new Material(Shader.Find("Sprites/Default"));
        rend.material = mat;

        // ── Animación: expandirse y desvanecerse en 0.5 segundos ─
        float explosionDuration = 0.5f;
        float maxScale = airStrikeRadius * 1.5f;
        float elapsed = 0f;

        while (elapsed < explosionDuration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / explosionDuration;

            // Escalar: de 0.5 a maxScale (expansión rápida)
            float scale = Mathf.Lerp(0.5f, maxScale, t);
            explosion.transform.localScale = Vector3.one * scale;

            // Color: de naranja brillante a rojo oscuro, desvaneciéndose
            float alpha = Mathf.Lerp(0.8f, 0f, t);
            mat.color = Color.Lerp(
                new Color(1f, 0.6f, 0f, alpha),   // naranja
                new Color(0.6f, 0f, 0f, 0f),       // rojo oscuro transparente
                t
            );

            yield return null;
        }

        Destroy(explosion);
    }

    /// <summary>
    /// Efecto de impacto del auto-attack. Flash pequeño en el punto de impacto.
    /// Puramente visual, sin física.
    /// </summary>
    [ClientRpc]
    private void ShowHitEffectClientRpc(Vector3 position)
    {
        StartCoroutine(HitEffectCoroutine(position));
    }

    private IEnumerator HitEffectCoroutine(Vector3 position)
    {
        // ── Flash de impacto: esfera pequeña que aparece y desaparece ─
        GameObject hit = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        hit.name = "HitEffect";
        Destroy(hit.GetComponent<Collider>());
        hit.transform.position = position;
        hit.transform.localScale = Vector3.one * 0.3f;

        Renderer rend = hit.GetComponent<Renderer>();
        Material mat  = new Material(Shader.Find("Sprites/Default"));
        mat.color     = new Color(1f, 1f, 0.3f, 0.9f); // amarillo brillante
        rend.material = mat;

        float duration = 0.25f;
        float elapsed  = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / duration;

            float scale = Mathf.Lerp(0.3f, 0.8f, t);
            hit.transform.localScale = Vector3.one * scale;

            float alpha = Mathf.Lerp(0.9f, 0f, t);
            mat.color = new Color(1f, 1f, 0.3f, alpha);

            yield return null;
        }

        Destroy(hit);
    }
}
