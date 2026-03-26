using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;

public class GameManager : NetworkBehaviour
{
    public static GameManager Instance { get; private set; }

    [Header("Game Over UI")]
    [SerializeField] private GameObject gameOverCanvas;
    [SerializeField] private TMP_Text   gameOverText;

    public NetworkVariable<int> winnerTeam =
        new NetworkVariable<int>(-1, NetworkVariableReadPermission.Everyone,
                                      NetworkVariableWritePermission.Server);

    public NetworkVariable<bool> gameOver =
        new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone,
                                         NetworkVariableWritePermission.Server);

    private void Awake()
    {
        if (Instance != null) { Destroy(gameObject); return; }
        Instance = this;
    }

    public override void OnNetworkSpawn()
    {
        gameOver.OnValueChanged += OnGameOverChanged;
        winnerTeam.OnValueChanged += OnWinnerChanged;
    }

    // Llamado por BaseData cuando una base muere (solo server)
    public void DeclareWinner(int team)
    {
        if (!IsServer || gameOver.Value) return;

        winnerTeam.Value = team;
        gameOver.Value = true;

        Debug.Log($"[GameManager] Equipo {team} ganó!");

        // Notificar a todos con RPC
        GameOverClientRpc(team);

        // Opcional: volver al menú después de unos segundos
        StartCoroutine(ReturnToMenuAfterDelay(5f));
    }

    // También llamado por TowerData cuando destruyen todas las torres de un equipo
    public void OnTowerDestroyed(int destroyedTeamId)
    {
        // Podés agregar lógica extra: ¿cuántas torres quedan?
        // Por ahora solo logeamos
        Debug.Log($"[GameManager] Torre del equipo {destroyedTeamId} destruida.");
    }

    [ClientRpc]
    private void GameOverClientRpc(int winner)
    {
        string teamName = winner == 0 ? "Equipo A" : "Equipo B";
        Debug.Log($"[GameManager] ¡{teamName} ganó la partida!");

        ShowGameOverUI(winner);

        // El servidor ya maneja su propio retorno en ReturnToMenuAfterDelay.
        // Los clientes se suscriben a OnClientStopped: cuando el host hace Shutdown(),
        // ese evento dispara y cargan el menú — sobrevive al despawn del NetworkObject.
        if (!IsServer)
            NetworkManager.OnClientStopped += _ => SceneManager.LoadScene(0);
    }

    private void ShowGameOverUI(int winner)
    {
        if (gameOverCanvas == null) return;

        var localHero = FindLocalHero();
        bool won = localHero != null && localHero.Team.Value == winner;
        string message = won ? "¡VICTORIA!" : "DERROTA";

        if (gameOverText != null)
            gameOverText.text = message;

        gameOverCanvas.SetActive(true);

        VivoxManager.Instance?.LeaveAllChannels();
    }

    private HeroData FindLocalHero()
    {
        foreach (var hero in FindObjectsByType<HeroData>(FindObjectsSortMode.None))
        {
            if (hero.IsOwner) return hero;
        }
        return null;
    }

    private System.Collections.IEnumerator ReturnToMenuAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        if (IsServer)
            NetworkManager.Singleton.Shutdown();
        SceneManager.LoadScene(0);
    }

    private void OnGameOverChanged(bool oldVal, bool newVal) { }
    private void OnWinnerChanged(int oldVal, int newVal) { }
}