using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Barra de salud en espacio mundo válida para cualquier entidad que
/// implemente IHasHealth (HeroData, MinionData, TowerData, BaseData).
///
/// Coloca este script en un Canvas hijo del prefab (World Space).
/// Busca automáticamente IHasHealth en el padre.
/// </summary>
public class WorldHealthBar : MonoBehaviour
{
    [Header("UI")]
    [Tooltip("Imagen con Image Type = Filled, Fill Method = Horizontal.")]
    [SerializeField] private Image fill;

    [Tooltip("Color cuando la salud está al máximo.")]
    [SerializeField] private Color colorFull = Color.green;

    [Tooltip("Color cuando la salud está baja.")]
    [SerializeField] private Color colorLow  = Color.red;

    [Header("Orientación")]
    [Tooltip("Rotación fija en espacio mundo. (90,0,0) para cámara top-down.")]
    [SerializeField] private Vector3 worldRotation = new Vector3(90f, 0f, 0f);

    // ─────────────────────────────────────────────────────────────

    private IHasHealth _data;
    private CanvasGroup _group;

    private void Awake()
    {
        _data = GetComponentInParent<IHasHealth>(includeInactive: true);

        _group = GetComponent<CanvasGroup>();
        if (_group == null)
            _group = gameObject.AddComponent<CanvasGroup>();
    }

    private void LateUpdate()
    {
        if (_data == null) return;

        bool visible = _data.Alive && _data.MaximumHealth > 0;
        _group.alpha = visible ? 1f : 0f;

        if (visible && fill != null)
        {
            float ratio     = _data.CurrentHealth / _data.MaximumHealth;
            fill.fillAmount = ratio;
            fill.color      = Color.Lerp(colorLow, colorFull, ratio);
        }

        transform.rotation = Quaternion.Euler(worldRotation);
    }
}
