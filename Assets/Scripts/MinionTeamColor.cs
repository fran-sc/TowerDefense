using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Colorea el minion según su equipo, en todos los clientes.
/// Mismo patrón que HeroData.OnTeamChanged, pero como componente separado
/// para no mezclar datos de juego con presentación visual.
///
/// SETUP: añadir este componente al prefab MinionRanged (raíz).
/// </summary>
public class MinionTeamColor : NetworkBehaviour
{
    [Header("Colores de equipo")]
    [SerializeField] private Color colorTeamA = Color.red;
    [SerializeField] private Color colorTeamB = Color.blue;

    // healthBarRoot se busca automáticamente por nombre — no requiere asignación en Inspector.
    private Transform  healthBarRoot;
    private MinionData _data;

    public override void OnNetworkSpawn()
    {
        _data = GetComponent<MinionData>();

        // Auto-find: buscar el hijo llamado "HealthBar" para excluir sus Renderers del coloreado.
        healthBarRoot = transform.Find("HealthBar");

        // ── POOL: usar método con nombre para poder desuscribirse ────
        // Si usamos un lambda, no podemos hacer -= después.
        // Al reutilizar del pool, OnNetworkSpawn se llama de nuevo y
        // la suscripción se acumularía (2 callbacks, 3 callbacks...).
        _data.Team.OnValueChanged += OnTeamValueChanged;

        // Aplicar el color inicial por si el cliente se unió después
        // de que Team.Value ya fue asignado (OnValueChanged no se dispara
        // por cambios anteriores a la suscripción).
        ApplyColor(_data.Team.Value);
    }

    /// <summary>
    /// POOL: desuscribirse al despawnear para evitar acumulación de callbacks.
    /// OnNetworkDespawn() se llama antes de que el handler devuelva el objeto al pool.
    /// </summary>
    public override void OnNetworkDespawn()
    {
        if (_data != null)
            _data.Team.OnValueChanged -= OnTeamValueChanged;
    }

    /// <summary>
    /// Callback con nombre (antes era lambda) para poder hacer -= en OnNetworkDespawn.
    /// </summary>
    private void OnTeamValueChanged(int previousValue, int newValue)
    {
        ApplyColor(newValue);
    }

    private void ApplyColor(int team)
    {
        if (team < 0) return; // sin equipo asignado aún

        Color c = team == 0 ? colorTeamA : colorTeamB;

        // Colorear todos los Renderers hijos excepto los de la health bar.
        // IsChildOf devuelve true si el transform está dentro de la jerarquía de healthBarRoot.
        foreach (Renderer rend in GetComponentsInChildren<Renderer>())
        {
            if (healthBarRoot != null && rend.transform.IsChildOf(healthBarRoot)) continue;
            rend.material.color = c;
        }
    }
}
