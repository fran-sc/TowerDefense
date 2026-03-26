using Unity.Netcode;
using UnityEngine;

public class BaseData : NetworkBehaviour, IHasHealth
{
    [Header("Configuración")]
    public int teamId;                        // 0 = Equipo A, 1 = Equipo B
    public float maxHealth = 1000f;

    public NetworkVariable<float> health =
        new NetworkVariable<float>(1000f, NetworkVariableReadPermission.Everyone,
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

        isAlive.OnValueChanged += (_, alive) => { if (!alive) gameObject.SetActive(false); };
    }

    // Cualquier enemigo puede llamar esto (héroe o minion)
    [ServerRpc(RequireOwnership = false)]
    public void TakeDamageServerRpc(float amount)
    {
        if (!IsServer || !isAlive.Value) return;

        health.Value = Mathf.Max(0, health.Value - amount);
        Debug.Log($"[Base {teamId}] Salud: {health.Value}/{maxHealth}");

        if (health.Value <= 0)
        {
            isAlive.Value = false;
            // El equipo contrario ganó
            int winnerTeam = teamId == 0 ? 1 : 0;
            GameManager.Instance?.DeclareWinner(winnerTeam);
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        // Los minions enemigos atacan la base al entrar en contacto
        if (!IsServer) return;

        var minion = other.GetComponent<MinionData>();
        if (minion != null && minion.Team.Value != teamId && minion.IsAlive.Value)
        {
            TakeDamageServerRpc(50f);  // Daño fijo por contacto de minion
        }
    }
}