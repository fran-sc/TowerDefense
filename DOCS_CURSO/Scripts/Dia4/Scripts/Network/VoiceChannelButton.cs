using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Botón de UI que muestra el canal de voz activo y permite cambiarlo.
/// Colocar en un Button dentro del HUD de juego.
/// El texto cambia entre "🎙 EQUIPO" y "🎙 TODOS" según el canal activo.
/// </summary>
public class VoiceChannelButton : MonoBehaviour
{
    [SerializeField] private TMP_Text label;
    [SerializeField] private Image    background;

    [SerializeField] private Color colorTeam  = new Color(0.2f, 0.6f, 1f);    // azul
    [SerializeField] private Color colorAll   = new Color(1f, 0.6f, 0.1f);   // naranja
    [SerializeField] private Color colorMuted = new Color(0.4f, 0.4f, 0.4f); // gris

    private void Update()
    {
        if (VivoxManager.Instance == null) return;

        switch (VivoxManager.Instance.ActiveChannel)
        {
            case VivoxManager.VoiceChannel.Team:
                if (label != null) label.text = "VOZ: EQUIPO";
                if (background != null) background.color = colorTeam;
                break;
            case VivoxManager.VoiceChannel.All:
                if (label != null) label.text = "VOZ: TODOS";
                if (background != null) background.color = colorAll;
                break;
            case VivoxManager.VoiceChannel.Muted:
                if (label != null) label.text = "VOZ: MUTE";
                if (background != null) background.color = colorMuted;
                break;
            default:
                if (label != null) label.text = "VOZ: OFF";
                break;
        }
    }

    /// <summary>Asignar al OnClick() del Button.</summary>
    public void OnButtonClicked()
    {
        VivoxManager.Instance?.ToggleChannel();
    }
}
