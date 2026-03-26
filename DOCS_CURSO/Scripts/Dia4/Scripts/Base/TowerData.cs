using Unity.Netcode;
using UnityEngine;

public class TowerData : NetworkBehaviour, IHasHealth
{
    [Header("Configuración")]
    public int teamId;                        // Asignado en el Inspector
    public float maxHealth = 500f;

    public NetworkVariable<float> health =
        new NetworkVariable<float>(500f, NetworkVariableReadPermission.Everyone,
                                         NetworkVariableWritePermission.Server);

    public NetworkVariable<bool> isAlive =
        new NetworkVariable<bool>(true, NetworkVariableReadPermission.Everyone,
                                        NetworkVariableWritePermission.Server);

    // IHasHealth
    public float CurrentHealth => health.Value;
    public float MaximumHealth => maxHealth;
    public bool  Alive         => isAlive.Value;

    public override void OnNetworkSpawn()
    {
        if (IsServer)
            health.Value = maxHealth;

        health.OnValueChanged  += OnHealthChanged;
        isAlive.OnValueChanged += OnAliveChanged;
    }

    [ServerRpc(RequireOwnership = false)]
    public void TakeDamageServerRpc(float amount)
    {
        if (!isAlive.Value) return;

        health.Value -= amount;

        if (health.Value <= 0)
        {
            health.Value = 0;
            isAlive.Value = false;
            OnTowerDestroyed();
        }
    }

    private void OnTowerDestroyed()
    {
        // Solo el servidor notifica al GameManager
        if (GameManager.Instance != null)
            GameManager.Instance.OnTowerDestroyed(teamId);
        // El visual lo maneja OnAliveChanged en todos los clientes
    }

    private void OnAliveChanged(bool oldVal, bool newVal)
    {
        // Se ejecuta en TODOS los clientes cuando isAlive cambia.
        // Así todos ocultan la torre al mismo tiempo.
        if (!newVal)
            gameObject.SetActive(false);
    }

    private void OnHealthChanged(float oldVal, float newVal)
    {
        Debug.Log($"[Torre] Salud: {newVal}/{maxHealth}");
    }
}