using TMPro;
using UnityEngine;

public class LobbyUI : MonoBehaviour
{
    [Header("UI Elements")]
    public TMP_InputField nameInput;
    public TMP_Text statusText;

    private void Start()
    {
        // Nombre por defecto
        nameInput.text = "Player" + Random.Range(100, 999);
    }

    // Este método lo va a llamar el botón "Crear Partida"
    public async void OnCreateClicked()
    {
        statusText.text = "Creando partida...";
        
        // Actualizar nombre en LobbyManager
        LobbyManager.Instance.PlayerName = nameInput.text;
        
        try
        {
            await LobbyManager.Instance.CreateLobby(nameInput.text + "'s Game");
            statusText.text = "¡Partida creada! Código: " + LobbyManager.Instance.CurrentLobby.LobbyCode;
        }
        catch (System.Exception e)
        {
            statusText.text = "Error: " + e.Message;
        }
    }

    // Este método lo va a llamar el botón "Buscar Partidas"
    public async void OnSearchClicked()
    {
        statusText.text = "Buscando partidas...";
        
        try
        {
            var lobbies = await LobbyManager.Instance.RefreshLobbies();
            statusText.text = "Encontradas: " + lobbies.Count + " partidas";
        }
        catch (System.Exception e)
        {
            statusText.text = "Error: " + e.Message;
        }
    }
}