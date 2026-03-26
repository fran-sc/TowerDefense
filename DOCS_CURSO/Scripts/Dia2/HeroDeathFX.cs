using System.Collections;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Efectos visuales de muerte para el owner del héroe:
///   · Pantalla en blanco y negro (via Volume global de URP)
///   · Panel oscuro de overlay con countdown de respawn
///
/// Solo corre en el cliente que es dueño del héroe (IsOwner).
/// Los demás clientes lo deshabilitan en OnNetworkSpawn.
///
/// ═══════════════════════════════════════════════════════════════
/// SETUP EN UNITY (resumen)
/// ═══════════════════════════════════════════════════════════════
/// 1. Escena: crear un GameObject "DeathVolume" con componente Volume.
///    - Mode: Global  · Weight: 0
///    - Profile: nuevo asset con override "Color Adjustments", Saturation = -100
///    - Tag: "DeathFX"  (crear el tag en Tags and Layers primero)
///
/// 2. Prefab del héroe: añadir un Canvas hijo en Screen Space - Overlay.
///    Dentro: panel oscuro semi-transparente + TextMeshProUGUI de countdown.
///    Desactivar ese Canvas por defecto.
///    Asignar los campos de este script en el Inspector.
/// </summary>
public class HeroDeathFX : NetworkBehaviour
{
    [Header("Overlay de muerte")]
    [Tooltip("GameObject raíz del Canvas de muerte (Screen Space Overlay). Desactivado por defecto.")]
    [SerializeField] private GameObject deathPanel;

    [Tooltip("Texto del countdown. Ejemplo: 'Respawn en 3s'.")]
    [SerializeField] private TextMeshProUGUI respawnText;

    [Header("Blanco y negro")]
    [Tooltip("Tag del Volume global en la escena que tiene ColorAdjustments con Saturation = -100.")]
    [SerializeField] private string deathVolumeTag = "DeathFX";

    // ─────────────────────────────────────────────────────────────

    private HeroData  _heroData;
    private Volume    _deathVolume;
    private Coroutine _countdown;

    // ═════════════════════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    public override void OnNetworkSpawn()
    {
        // Este script solo tiene sentido para el dueño del héroe.
        // Los demás clientes no necesitan ver su propio contador de respawn.
        if (!IsOwner)
        {
            enabled = false;
            return;
        }

        _heroData = GetComponent<HeroData>();

        // Buscar el Volume de blanco y negro en la escena por tag.
        // Usamos FindObjectsByType (API moderna de Unity 6, reemplaza FindObjectsOfType).
        foreach (var v in FindObjectsByType<Volume>(FindObjectsSortMode.None))
        {
            if (v.CompareTag(deathVolumeTag))
            {
                _deathVolume = v;
                break;
            }
        }

        if (_deathVolume == null)
            Debug.LogWarning($"[HeroDeathFX] No se encontró ningún Volume con tag '{deathVolumeTag}'. " +
                             "El efecto B&N no funcionará. Creá el Volume en la escena y asignale ese tag.");

        // Suscribirse al cambio de vida del héroe.
        // OnValueChanged recibe (valorAnterior, valorNuevo).
        _heroData.IsAlive.OnValueChanged += (_, alive) =>
        {
            if (alive) OnRespawn();
            else       OnDeath();
        };

        // Estado inicial: asegurarnos de que el panel empiece oculto.
        SetEffects(false);

        // Si el héroe spawnea ya muerto (caso raro pero posible), activar efectos.
        if (!_heroData.IsAlive.Value)
            OnDeath();
    }

    // ═════════════════════════════════════════════════════════════
    // MUERTE Y RESPAWN
    // ═════════════════════════════════════════════════════════════

    private void OnDeath()
    {
        SetEffects(true);

        // Cancelar cualquier countdown previo (seguridad ante muertes rápidas).
        if (_countdown != null) StopCoroutine(_countdown);
        _countdown = StartCoroutine(RespawnCountdown(_heroData.RespawnDelay));
    }

    private void OnRespawn()
    {
        SetEffects(false);

        if (_countdown != null)
        {
            StopCoroutine(_countdown);
            _countdown = null;
        }
    }

    // ═════════════════════════════════════════════════════════════
    // EFECTOS
    // ═════════════════════════════════════════════════════════════

    private void SetEffects(bool active)
    {
        // Panel de overlay (bloquea la vista, da sensación de muerte)
        if (deathPanel != null)
            deathPanel.SetActive(active);

        // Volume de blanco y negro.
        // weight = 0 → sin efecto   weight = 1 → efecto completo
        if (_deathVolume != null)
            _deathVolume.weight = active ? 1f : 0f;
    }

    // ═════════════════════════════════════════════════════════════
    // COUNTDOWN
    // ═════════════════════════════════════════════════════════════

    private IEnumerator RespawnCountdown(float seconds)
    {
        float remaining = seconds;

        while (remaining > 0f)
        {
            if (respawnText != null)
                respawnText.text = $"Respawn en {Mathf.CeilToInt(remaining)}s";

            remaining -= Time.deltaTime;
            yield return null; // esperar un frame
        }

        // Al terminar el countdown el servidor ya debería haber respawneado al héroe.
        // OnRespawn() se disparará via IsAlive.OnValueChanged.
        // Limpiamos el texto por si acaso hay un frame de desfase.
        if (respawnText != null)
            respawnText.text = string.Empty;
    }
}
