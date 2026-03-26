# Ejercicio 1 — Solución

## OnlineServicesInitializer.cs

```csharp
using UnityEngine;

/// <summary>
/// Inicializa los sistemas necesarios para Relay y Lobby.
/// Adjuntar al NetworkManager o a un GameObject en la escena.
/// </summary>
public class OnlineServicesInitializer : MonoBehaviour
{
    [Header("Configuración")]
    [SerializeField] private bool autoCreateManagers = true;
    [SerializeField] private bool enableDebugConsole = true;

    private void Awake()
    {
        if (!autoCreateManagers) return;

        // Crear RelayManager si no existe
        if (RelayManager.Instance == null)
        {
            var relayGO = new GameObject("RelayManager");
            relayGO.AddComponent<RelayManager>();
            DontDestroyOnLoad(relayGO);
            Debug.Log("[Init] RelayManager creado.");
        }

        // Crear LobbyManager si no existe
        if (LobbyManager.Instance == null)
        {
            var lobbyGO = new GameObject("LobbyManager");
            lobbyGO.AddComponent<LobbyManager>();
            DontDestroyOnLoad(lobbyGO);
            Debug.Log("[Init] LobbyManager creado.");
        }

        // Crear DebugConsole si está habilitada y no existe
        if (enableDebugConsole && FindObjectOfType<DebugConsole>() == null)
        {
            var consoleGO = new GameObject("DebugConsole");
            consoleGO.AddComponent<DebugConsole>();
            DontDestroyOnLoad(consoleGO);
            Debug.Log("[Init] DebugConsole creado.");
        }
    }
}
```

## Puntos clave

1. **`[SerializeField] private bool`** — expone la variable en el Inspector pero la mantiene privada en código

2. **`RelayManager.Instance == null`** — verificamos si el singleton ya existe antes de crear uno nuevo

3. **`new GameObject("nombre")`** — crea un GameObject vacío con ese nombre

4. **`.AddComponent<T>()`** — agrega un componente al GameObject

5. **`DontDestroyOnLoad(go)`** — el objeto no se destruye al cambiar de escena

6. **`FindObjectOfType<T>()`** — busca si existe algún objeto con ese componente (más lento que singleton, pero funciona para cualquier tipo)

## Errores comunes

| Error | Causa | Solución |
|-------|-------|----------|
| `NullReferenceException` al usar `RelayManager.Instance` | El manager no se creó | Verificar que `OnlineServicesInitializer` está en la escena |
| Se crean múltiples managers | Falta el check `== null` | Agregar la verificación antes de crear |
| Managers desaparecen al cambiar escena | Falta `DontDestroyOnLoad` | Agregarlo después de crear el GameObject |
