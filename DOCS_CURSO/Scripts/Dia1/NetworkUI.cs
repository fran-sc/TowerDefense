using Unity.Netcode;
using UnityEngine;

/// <summary>
/// UI temporal de conexión para pruebas en el Día 1.
///
/// Usa OnGUI (el sistema legacy de UI de Unity) para no depender de
/// ningún Canvas ni prefab adicional. Rápido de implementar para testing.
///
/// En el Día 3 este script será reemplazado por el flujo completo de
/// Lobby + Relay con UI propia.
/// </summary>
public class NetworkUI : MonoBehaviour
{
    private void OnGUI()
    {
        // OnGUI puede correr antes de que NetworkManager termine de inicializarse.
        // Singleton es null en ese caso → NullReferenceException sin este guard.
        if (NetworkManager.Singleton == null) return;

        // Si ya estamos conectados, no mostrar los botones.
        if (NetworkManager.Singleton.IsClient || NetworkManager.Singleton.IsServer)
        {
            DrawConnectedStatus();
            return;
        }

        DrawConnectionButtons();
    }

    private void DrawConnectionButtons()
    {
        GUILayout.BeginArea(new Rect(10, 10, 220, 120));
        GUILayout.Label("--- Conexión ---");

        // HOST: levanta el servidor Y se conecta como cliente.
        // Es la opción más común para testing local.
        if (GUILayout.Button("Iniciar como Host"))
            NetworkManager.Singleton.StartHost();

        // CLIENT: solo se conecta como cliente. Requiere que ya haya un Host.
        if (GUILayout.Button("Iniciar como Client"))
            NetworkManager.Singleton.StartClient();

        // SERVER: levanta solo el servidor, sin cliente local.
        // Útil para simular un servidor dedicado.
        if (GUILayout.Button("Iniciar como Server (sin cliente)"))
            NetworkManager.Singleton.StartServer();

        GUILayout.EndArea();
    }

    private void DrawConnectedStatus()
    {
        GUILayout.BeginArea(new Rect(10, 10, 280, 80));

        string role = "";
        if (NetworkManager.Singleton.IsHost)   role = "HOST (Servidor + Cliente)";
        else if (NetworkManager.Singleton.IsServer) role = "SERVER";
        else if (NetworkManager.Singleton.IsClient) role = "CLIENT";

        GUILayout.Label($"Conectado como: {role}");
        GUILayout.Label($"ClientId local: {NetworkManager.Singleton.LocalClientId}");
        GUILayout.Label($"Clientes conectados: {NetworkManager.Singleton.ConnectedClients.Count}");

        GUILayout.EndArea();
    }
}
