using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Pool de objetos en red: recicla GameObjects en vez de crear y destruir.
///
/// ═══════════════════════════════════════════════════════════════
/// CONCEPTO: OBJECT POOLING
/// ═══════════════════════════════════════════════════════════════
/// Sin pooling:
///   Instantiate() → pide memoria al sistema
///   Destroy()     → libera memoria → Garbage Collector frena el juego
///
/// Con pooling:
///   Pool.Get()    → reactiva un objeto que ya existía (sin pedir memoria)
///   Pool.Return() → desactiva el objeto (sin liberar memoria)
///
/// Resultado: cero garbage collection, cero micro-stutters.
///
/// ═══════════════════════════════════════════════════════════════
/// INTEGRACIÓN CON NETCODE: INetworkPrefabInstanceHandler
/// ═══════════════════════════════════════════════════════════════
/// Netcode permite registrar un "handler" por prefab que reemplaza
/// Instantiate/Destroy internamente:
///
///   handler.Instantiate() → llamado en CLIENTES cuando reciben un spawn
///   handler.Destroy()     → llamado en AMBOS cuando Despawn(destroy: true)
///
/// En el SERVIDOR, usamos pool.Get() manualmente antes de Spawn().
/// En los CLIENTES, el handler lo hace automáticamente.
///
/// ═══════════════════════════════════════════════════════════════
/// SETUP EN UNITY
/// ═══════════════════════════════════════════════════════════════
/// 1. Crear un GameObject vacío "NetworkObjectPool" en la escena.
/// 2. Añadir este componente.
/// 3. En el Inspector, agregar entradas a "Pooled Prefabs":
///    · Minion Prefab, Prewarm Count = 15
///    · Rocket Prefab, Prewarm Count = 8
/// 4. NO necesita NetworkObject (no se replica en la red).
/// </summary>
public class NetworkObjectPool : MonoBehaviour
{
    // ─────────────────────────────────────────────────────────────
    // Singleton — accesible desde cualquier script con
    // NetworkObjectPool.Instance
    // ─────────────────────────────────────────────────────────────

    public static NetworkObjectPool Instance { get; private set; }

    // ─────────────────────────────────────────────────────────────
    // Configuración en Inspector
    // ─────────────────────────────────────────────────────────────

    [Serializable]
    public struct PoolConfigEntry
    {
        [Tooltip("El prefab registrado en NetworkManager → Network Prefabs.")]
        public GameObject prefab;

        [Tooltip("Cuántas instancias pre-crear al iniciar. " +
                 "Si se agotan en runtime, se crean más (con warning).")]
        public int prewarmCount;
    }

    [Header("Prefabs a polear")]
    [Tooltip("Lista de prefabs de red que se reciclarán en vez de crear/destruir.")]
    [SerializeField] private List<PoolConfigEntry> pooledPrefabs;

    // ─────────────────────────────────────────────────────────────
    // Estado interno
    // ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Key: prefab InstanceID → Value: cola de instancias inactivas listas para usar.
    /// </summary>
    private readonly Dictionary<int, Queue<GameObject>> _pools = new();

    /// <summary>
    /// Key: prefab InstanceID → Value: referencia al prefab original.
    /// Necesario para crear instancias nuevas cuando el pool se agota.
    /// </summary>
    private readonly Dictionary<int, GameObject> _prefabLookup = new();

    /// <summary>
    /// Key: instancia InstanceID → Value: prefab InstanceID.
    /// Permite saber a qué pool devolver una instancia cuando Netcode
    /// llama handler.Destroy().
    /// </summary>
    private readonly Dictionary<int, int> _instanceToPrefab = new();

    /// <summary>Referencias a los handlers para evitar garbage collection.</summary>
    private readonly List<PooledPrefabHandler> _handlers = new();

    private bool _hasRegistered;

    // ═════════════════════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    private void Awake()
    {
        // Singleton clásico: solo puede haber uno.
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Start()
    {
        // Suscribirse a los eventos de inicio de red.
        // Los handlers deben registrarse ANTES de que se spawnee ningún
        // objeto pooleable. Estos eventos se disparan justo cuando la
        // sesión de red arranca, antes del primer spawn.
        NetworkManager.Singleton.OnServerStarted += RegisterAll;
        NetworkManager.Singleton.OnClientStarted += RegisterAll;
    }

    private void OnDestroy()
    {
        // Limpiar suscripciones y handlers al destruir el pool.
        if (NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnServerStarted -= RegisterAll;
            NetworkManager.Singleton.OnClientStarted -= RegisterAll;

            // Desregistrar handlers de Netcode.
            if (_hasRegistered)
            {
                foreach (var entry in pooledPrefabs)
                    NetworkManager.Singleton.PrefabHandler.RemoveHandler(entry.prefab);
            }
        }

        // Destruir todos los objetos inactivos en el pool.
        // Los activos (spawneados) se destruyen por Netcode al cerrar la sesión.
        foreach (var queue in _pools.Values)
        {
            while (queue.Count > 0)
            {
                var obj = queue.Dequeue();
                if (obj != null) Destroy(obj);
            }
        }

        if (Instance == this) Instance = null;
    }

    // ═════════════════════════════════════════════════════════════
    // REGISTRO DE HANDLERS + PRE-WARM
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Se llama cuando la sesión de red arranca (Host, Client o Server).
    /// Registra un handler por cada prefab y pre-crea las instancias.
    /// </summary>
    private void RegisterAll()
    {
        // El host es servidor Y cliente → este callback se dispara dos veces.
        // Con este flag evitamos registrar doble.
        if (_hasRegistered) return;
        _hasRegistered = true;

        foreach (var entry in pooledPrefabs)
        {
            int prefabId = entry.prefab.GetInstanceID();

            _prefabLookup[prefabId] = entry.prefab;
            _pools[prefabId]        = new Queue<GameObject>();

            // Pre-warm: crear N instancias desactivadas.
            // Estas instancias ya existen en memoria, listas para activarse
            // instantáneamente cuando se necesiten.
            for (int i = 0; i < entry.prewarmCount; i++)
            {
                GameObject instance = Instantiate(entry.prefab);
                instance.SetActive(false);
                _pools[prefabId].Enqueue(instance);
                _instanceToPrefab[instance.GetInstanceID()] = prefabId;
            }

            // Registrar el handler con Netcode.
            // A partir de ahora, Netcode usará nuestro handler en vez de
            // Instantiate/Destroy para este prefab.
            var handler = new PooledPrefabHandler(this, prefabId);
            _handlers.Add(handler);
            NetworkManager.Singleton.PrefabHandler.AddHandler(entry.prefab, handler);
        }

        Debug.Log($"[NetworkObjectPool] {pooledPrefabs.Count} prefabs registrados. " +
                  $"Total instancias pre-creadas: {_instanceToPrefab.Count}");
    }

    // ═════════════════════════════════════════════════════════════
    // API PÚBLICA — usada por MinionSpawner, HeroAttack, etc.
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Obtiene un objeto del pool, posicionado y activado.
    /// Si el pool está vacío, crea una instancia nueva (fallback seguro).
    ///
    /// Usar en el SERVIDOR en vez de Instantiate():
    ///   var go = NetworkObjectPool.Instance.Get(prefab, pos, rot);
    ///   go.GetComponent&lt;NetworkObject&gt;().Spawn();
    /// </summary>
    public GameObject Get(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        int prefabId = prefab.GetInstanceID();
        return GetFromPool(prefabId, position, rotation);
    }

    // ═════════════════════════════════════════════════════════════
    // MÉTODOS INTERNOS — usados por el handler y por Get()
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Saca un objeto del pool o crea uno nuevo si el pool está vacío.
    /// </summary>
    internal GameObject GetFromPool(int prefabId, Vector3 position, Quaternion rotation)
    {
        GameObject instance;

        if (_pools.TryGetValue(prefabId, out var queue) && queue.Count > 0)
        {
            // ── Reutilizar un objeto existente ────────────────────────
            instance = queue.Dequeue();
        }
        else
        {
            // ── Pool agotado: crear uno nuevo (fallback) ──────────────
            // Esto no debería pasar si el prewarmCount es suficiente.
            // El warning ayuda al estudiante a calibrar el tamaño del pool.
            instance = Instantiate(_prefabLookup[prefabId]);
            _instanceToPrefab[instance.GetInstanceID()] = prefabId;

            Debug.LogWarning($"[NetworkObjectPool] Pool agotado para " +
                $"'{_prefabLookup[prefabId].name}'. Creando instancia nueva. " +
                $"Considerar aumentar prewarmCount en el Inspector.");
        }

        // Posicionar y activar.
        instance.transform.SetPositionAndRotation(position, rotation);
        instance.SetActive(true);
        return instance;
    }

    /// <summary>
    /// Devuelve un objeto al pool (lo desactiva, no lo destruye).
    /// </summary>
    internal void ReturnToPool(int prefabId, GameObject instance)
    {
        instance.SetActive(false);

        if (_pools.TryGetValue(prefabId, out var queue))
            queue.Enqueue(instance);
    }

    // ═════════════════════════════════════════════════════════════
    // HANDLER INTERNO — implementa INetworkPrefabInstanceHandler
    //
    // Netcode llama a estos métodos automáticamente:
    //   · Instantiate() → en CLIENTES cuando reciben un spawn del servidor
    //   · Destroy()     → en AMBOS cuando Despawn(destroy: true)
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Handler por prefab. Se crea uno por cada entrada en pooledPrefabs.
    /// Netcode lo llama en vez de Object.Instantiate / Object.Destroy.
    /// </summary>
    private class PooledPrefabHandler : INetworkPrefabInstanceHandler
    {
        private readonly NetworkObjectPool _pool;
        private readonly int _prefabId;

        public PooledPrefabHandler(NetworkObjectPool pool, int prefabId)
        {
            _pool     = pool;
            _prefabId = prefabId;
        }

        /// <summary>
        /// Netcode llama esto en los CLIENTES cuando reciben un mensaje
        /// de spawn del servidor. En vez de Instantiate(), sacamos del pool.
        /// </summary>
        public NetworkObject Instantiate(ulong ownerClientId, Vector3 position, Quaternion rotation)
        {
            GameObject instance = _pool.GetFromPool(_prefabId, position, rotation);
            return instance.GetComponent<NetworkObject>();
        }

        /// <summary>
        /// Netcode llama esto en AMBOS (server + clients) cuando se hace
        /// Despawn(destroy: true). En vez de Object.Destroy(), devolvemos al pool.
        /// </summary>
        public void Destroy(NetworkObject networkObject)
        {
            _pool.ReturnToPool(_prefabId, networkObject.gameObject);
        }
    }
}
