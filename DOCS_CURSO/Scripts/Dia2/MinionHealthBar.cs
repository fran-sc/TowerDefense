using UnityEngine;

/// <summary>
/// Barra de salud 3D del minion. Escala el mesh "Red" (hijo del HealthBar)
/// proporcionalmente a Health/MaxHealth.
///
/// ═══════════════════════════════════════════════════════════════
/// SETUP: añadir este componente al GameObject "HealthBar" (hijo del prefab).
/// No requiere asignar nada en el Inspector: encuentra los hijos por nombre.
/// ═══════════════════════════════════════════════════════════════
///
/// Estructura REAL del prefab (HealthBar es el padre de este script):
///   HealthBar  ← este componente va aquí
///   ├── RedAnchor   (posición -0.5 en X = borde izquierdo)
///   │   └── Red     (MeshRenderer — el fill que se escala, HIJO de RedAnchor)
///   └── GreenAnchor (posición +0.5 en X = borde derecho)
///
/// IMPORTANTE: Red es hijo de RedAnchor, no hermano.
/// Por eso usamos la ruta "RedAnchor/Red" al buscarlo.
/// Las posiciones de Red son en el espacio LOCAL de RedAnchor (x=0 = borde izq).
///
/// Técnica: scale-based fill anclado a la izquierda.
///   scale.x = barWidth            → ancho proporcional a la salud
///   pos.x   = barWidth / 2        → ancla el borde izquierdo en el origen de RedAnchor
///
/// ROTACIÓN: NO se toca desde este script. El HealthBar tiene una rotación
/// local de -51.5° en X definida en el prefab, calibrada para la cámara del juego.
/// Forzar una rotación mundial aquí la invalidaría.
/// </summary>
public class MinionHealthBar : MonoBehaviour
{
    private MinionData _data;
    private Transform  _red;
    private float      _leftEdge;
    private float      _fullWidth;

    // ═════════════════════════════════════════════════════════════
    // LIFECYCLE
    // ═════════════════════════════════════════════════════════════

    private void Awake()
    {
        // MinionData está en la raíz del prefab (padre del HealthBar).
        _data = GetComponentInParent<MinionData>(includeInactive: true);

        // Red es HIJO de RedAnchor en el prefab — buscar con ruta completa.
        // transform.Find("Red") solo busca hijos directos y devolvería null.
        _red = transform.Find("RedAnchor/Red");

        Transform redAnchor   = transform.Find("RedAnchor");
        Transform greenAnchor = transform.Find("GreenAnchor");

        if (redAnchor != null && greenAnchor != null)
        {
            // _leftEdge = 0 porque Red vive en el espacio local de RedAnchor:
            // su origen (x=0) ya está en el borde izquierdo de la barra.
            _leftEdge  = 0f;
            // fullWidth = distancia entre anchors (en espacio de HealthBar = en espacio de RedAnchor
            // porque todos los scales son 1).
            _fullWidth = greenAnchor.localPosition.x - redAnchor.localPosition.x; //  1.0
        }
        else
        {
            _leftEdge  = 0f;
            _fullWidth = 1.0f;
        }

        if (_red == null)
            Debug.LogWarning("[MinionHealthBar] No se encontró 'RedAnchor/Red'. " +
                             "Verificar la jerarquía: HealthBar → RedAnchor → Red.");
    }

    private void LateUpdate()
    {
        if (_data == null || _red == null) return;

        // ── Visibilidad ──────────────────────────────────────────
        bool visible = _data.IsAlive.Value && _data.MaxHealth.Value > 0;
        _red.gameObject.SetActive(visible);
        if (!visible) return;

        // ── Fill: escalar y posicionar anclado a la izquierda ───
        float ratio = Mathf.Clamp01((float)_data.Health.Value / _data.MaxHealth.Value);

        // barWidth → ancho proporcional a la salud actual
        float barWidth = ratio * _fullWidth;

        // Escala en X sin alterar Y ni Z
        Vector3 s = _red.localScale;
        _red.localScale = new Vector3(barWidth, s.y, s.z);

        // Posición: el pivot del mesh está en su centro, así que sumamos
        // barWidth/2 al borde izquierdo para que la barra crezca de izq. a der.
        Vector3 p = _red.localPosition;
        _red.localPosition = new Vector3(_leftEdge + barWidth * 0.5f, p.y, p.z);
    }
}
