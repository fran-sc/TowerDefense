using Unity.Netcode;
using UnityEngine;

public class TowerAttack : NetworkBehaviour
{
    [Header("Stats")]
    [SerializeField] float range = 15f;
    [SerializeField] float attackInterval = 2f;
    [SerializeField] float damage = 30f;

    [Header("Prioridad")]
    [SerializeField] bool prioritizeHeroes = true;  // Las torres reales priorizan héroes

    private TowerData towerData;
    private float attackTimer;
    private Transform currentTarget;

    public override void OnNetworkSpawn()
    {
        towerData = GetComponent<TowerData>();

        // Solo el servidor corre la IA
        if (!IsServer)
        {
            enabled = false;
            return;
        }
    }

    private void Update()
    {
        if (towerData == null) return;
        if (!towerData.isAlive.Value) return;

        attackTimer += Time.deltaTime;
        if (attackTimer >= attackInterval)
        {
            attackTimer = 0;
            FindAndAttack();
        }
    }

    private void FindAndAttack()
    {
        // Buscar todos los objetos en rango
        Collider[] hits = Physics.OverlapSphere(transform.position, range);
        Transform bestTarget = null;
        float closestDist = float.MaxValue;

        foreach (var hit in hits)
        {
            // Intentar target a héroe enemigo
            var hero = hit.GetComponent<HeroData>();
            if (hero != null && hero.Team.Value != towerData.teamId && hero.IsAlive.Value)
            {
                if (prioritizeHeroes)
                {
                    bestTarget = hit.transform;
                    break;  // Los héroes tienen prioridad absoluta
                }
                float dist = Vector3.Distance(transform.position, hit.transform.position);
                if (dist < closestDist) { closestDist = dist; bestTarget = hit.transform; }
            }

            // Si no hay héroe, atacar minion enemigo
            if (!prioritizeHeroes || bestTarget == null)
            {
                var minion = hit.GetComponent<MinionData>();
                if (minion != null && minion.Team.Value != towerData.teamId && minion.IsAlive.Value)
                {
                    float dist = Vector3.Distance(transform.position, hit.transform.position);
                    if (dist < closestDist) { closestDist = dist; bestTarget = hit.transform; }
                }
            }
        }

        if (bestTarget == null) return;

        // Atacar al target
        var targetHero = bestTarget.GetComponent<HeroData>();
        if (targetHero != null)
        {
            targetHero.TakeDamage((int)damage);
            ShowAttackFxClientRpc(bestTarget.GetComponent<NetworkObject>().NetworkObjectId);
            return;
        }

        var targetMinion = bestTarget.GetComponent<MinionData>();
        if (targetMinion != null)
        {
            targetMinion.TakeDamage((int)damage);
            ShowAttackFxClientRpc(targetMinion.GetComponent<NetworkObject>().NetworkObjectId);
        }
    }

    [ClientRpc]
    private void ShowAttackFxClientRpc(ulong targetNetId)
    {
        // Mostrar rayo/proyectil visual hacia el target
        // (pueden usar LineRenderer o un proyectil simple)
        Debug.Log($"[Torre] Disparando a objeto {targetNetId}");
    }

    private void OnDrawGizmosSelected()
    {
        // Ver el rango de la torre en el editor
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, range);
    }
}