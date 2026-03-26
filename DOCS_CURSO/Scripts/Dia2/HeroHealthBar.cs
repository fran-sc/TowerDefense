using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Barra de salud en espacio mundo, visible para todos los clientes.
///
/// Se coloca en un Canvas hijo del helicóptero (Render Mode: World Space).
/// Lee Health y MaxHealth de HeroData cada frame (polling) para no depender
/// del orden de inicialización de NetworkVariables y subscripciones.
///
/// ¿Por qué polling en lugar de OnValueChanged?
/// Porque el Canvas se inicializa en el mismo frame que el NetworkObject,
/// y el orden entre Start() y OnNetworkSpawn() no está garantizado.
/// Con polling simplemente leemos el valor cuando ya existe, sin riesgo
/// de subscribirnos antes de que HeroData esté inicializado.
/// En un juego con 4 jugadores, 4 lecturas de int por frame son insignificantes.
/// </summary>
public class HeroHealthBar : MonoBehaviour
{
    [Header("UI")]
    [Tooltip("Imagen con Image Type = Filled, Fill Method = Horizontal.")]
    [SerializeField] private Image fill;

    [Tooltip("Color cuando la salud está al máximo.")]
    [SerializeField] private Color colorFull = Color.green;

    [Tooltip("Color cuando la salud está baja.")]
    [SerializeField] private Color colorLow  = Color.red;

    // ─────────────────────────────────────────────────────────────

    private HeroData    _data;
    private CanvasGroup _group;

    private void Awake()
    {
        // GetComponentInParent busca HeroData en el padre (raíz del helicóptero).
        // includeInactive: true por si el héroe spawnea desactivado temporalmente.
        _data = GetComponentInParent<HeroData>(includeInactive: true);

        // CanvasGroup permite controlar la opacidad del Canvas entero
        // sin desactivar el GameObject (si lo desactivamos, LateUpdate no corre
        // y no podemos volver a activarlo desde aquí).
        _group = GetComponent<CanvasGroup>();
        if (_group == null)
            _group = gameObject.AddComponent<CanvasGroup>();
    }

    private void LateUpdate()
    {
        if (_data == null) return;

        // ── Visibilidad ──────────────────────────────────────────
        // Ocultamos la barra si el héroe está muerto o sin salud máxima inicializada.
        bool visible = _data.IsAlive.Value && _data.MaxHealth.Value > 0;
        _group.alpha = visible ? 1f : 0f;

        // ── Fill ─────────────────────────────────────────────────
        if (visible && fill != null)
        {
            float ratio    = (float)_data.Health.Value / _data.MaxHealth.Value;
            fill.fillAmount = ratio;
            fill.color      = Color.Lerp(colorLow, colorFull, ratio);
        }

        // ── Orientación ──────────────────────────────────────────
        // Fijamos la rotación mundial a (90, 0, 0) para que el Canvas quede
        // horizontal (paralelo al suelo), visible desde la cámara top-down.
        // Esto cancela la rotación Y que hereda del helicóptero padre.
        transform.rotation = Quaternion.Euler(90f, 0f, 0f);
    }
}
