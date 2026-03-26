using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;
using Unity.Services.Lobbies.Models;
using System.Collections.Generic;

public class LobbyUI : MonoBehaviour
{
    [Header("UI Elements")]
    public TMP_InputField nameInput;
    public TMP_Text statusText;
    public GameObject startButton;

    [Tooltip("El Canvas raíz del menú (contiene CameraCANVAS). Se desactiva al entrar al juego.")]
    public GameObject menuCanvas;

    [Header("Join by Code")]
    public TMP_InputField codeInput;

    [Header("Lobby List")]
    public Transform lobbyListContent;  // El "Content" del ScrollView
    public GameObject lobbyItemPrefab;  // Prefab con botón para cada lobby

    private List<GameObject> lobbyItems = new List<GameObject>();

    private void Start()
    {
        nameInput.text = "Player" + Random.Range(100, 999);
        if (startButton != null) startButton.SetActive(false);
        LobbyManager.Instance.OnGameStarted += OnHostStartedGame;
    }

    private void OnDestroy()
    {
        if (LobbyManager.Instance != null)
            LobbyManager.Instance.OnGameStarted -= OnHostStartedGame;
    }

    private void OnHostStartedGame()
    {
        if (LobbyManager.Instance.IsLobbyHost()) return;

        if (!RelayManager.Instance.IsRelayConnected)
        {
            statusText.text = "Error: Relay no configurado";
            return;
        }

        NetworkManager.Singleton.StartClient();
        (menuCanvas != null ? menuCanvas : gameObject).SetActive(false);
    }

    public async void OnCreateClicked()
    {
        statusText.text = "Creando partida...";
        LobbyManager.Instance.PlayerName = nameInput.text;

        try
        {
            await LobbyManager.Instance.CreateLobby(nameInput.text + "'s Game");
            statusText.text = "¡Partida creada! Código: " + LobbyManager.Instance.CurrentLobby.LobbyCode;
            if (startButton != null) startButton.SetActive(true);
        }
        catch (System.Exception e)
        {
            statusText.text = "Error: " + e.Message;
        }
    }

    public async void OnQuickJoinClicked()
    {
        statusText.text = "Buscando partida...";
        LobbyManager.Instance.PlayerName = nameInput.text;

        try
        {
            await LobbyManager.Instance.QuickJoin();
            bool isHost = LobbyManager.Instance.IsLobbyHost();
            statusText.text = isHost ? "¡Partida creada! Esperando jugadores..." : "¡Unido! Esperando inicio...";
            if (startButton != null) startButton.SetActive(isHost);
        }
        catch (System.Exception e)
        {
            statusText.text = "Error: " + e.Message;
        }
    }

    public async void OnSearchClicked()
    {
        statusText.text = "Buscando partidas...";

        try
        {
            var lobbies = await LobbyManager.Instance.RefreshLobbies();
            statusText.text = "Encontradas: " + lobbies.Count + " partidas";
            PopulateLobbyList(lobbies);
        }
        catch (System.Exception e)
        {
            statusText.text = "Error: " + e.Message;
        }
    }

    private void PopulateLobbyList(List<Lobby> lobbies)
    {
        // Limpiar lista anterior
        foreach (var item in lobbyItems)
            Destroy(item);
        lobbyItems.Clear();

        // Crear item por cada lobby
        foreach (var lobby in lobbies)
        {
            var item = Instantiate(lobbyItemPrefab, lobbyListContent);
            item.SetActive(true);

            // Configurar texto
            var text = item.GetComponentInChildren<TMP_Text>();
            if (text != null)
                text.text = $"{lobby.Name} ({lobby.Players.Count}/{lobby.MaxPlayers})";

            // Configurar botón
            var button = item.GetComponent<Button>();
            if (button != null)
            {
                string lobbyId = lobby.Id; // Capturar para el closure
                button.onClick.AddListener(() => JoinLobbyById(lobbyId));
            }

            lobbyItems.Add(item);
        }
    }

    private async void JoinLobbyById(string lobbyId)
    {
        statusText.text = "Uniéndose...";

        try
        {
            await LobbyManager.Instance.JoinLobbyById(lobbyId);
            statusText.text = "¡Unido! Esperando inicio...";
            if (startButton != null) startButton.SetActive(false);
        }
        catch (System.Exception e)
        {
            statusText.text = "Error: " + e.Message;
        }
    }

    public async void OnJoinByCodeClicked()
    {
        if (string.IsNullOrEmpty(codeInput.text))
        {
            statusText.text = "Ingresa un código";
            return;
        }

        statusText.text = "Uniéndose...";

        try
        {
            await LobbyManager.Instance.JoinLobbyByCode(codeInput.text.ToUpper());
            statusText.text = "¡Unido! Esperando inicio...";
            if (startButton != null) startButton.SetActive(false);
        }
        catch (System.Exception e)
        {
            statusText.text = "Error: " + e.Message;
        }
    }

    public async void OnStartGameClicked()
    {
        statusText.text = "Iniciando partida...";

        try
        {
            NetworkManager.Singleton.StartHost();
            await LobbyManager.Instance.MarkGameAsStarted();
            (menuCanvas != null ? menuCanvas : gameObject).SetActive(false);
        }
        catch (System.Exception e)
        {
            statusText.text = "Error: " + e.Message;
        }
    }
}