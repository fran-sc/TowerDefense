# Ejercicio 2 — Solución

## LobbyUI.cs completo

```csharp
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
```

## Estructura del Canvas

```
Canvas
└── LobbyPanel (con LobbyUI.cs)
    ├── TitleText         "MOBA Online"
    ├── NameInput         InputField para el nombre
    ├── CreateButton      Botón "Crear Partida"
    ├── SearchButton      Botón "Buscar Partidas"
    └── StatusText        "Listo para conectar"
```

## Conexiones en Inspector

### LobbyUI (en LobbyPanel)
| Campo | Arrastrar |
|-------|-----------|
| Name Input | NameInput |
| Status Text | StatusText |

### CreateButton → OnClick()
1. Click en **+**
2. Arrastrar **LobbyPanel**
3. Elegir: **LobbyUI → OnCreateClicked**

### SearchButton → OnClick()
1. Click en **+**
2. Arrastrar **LobbyPanel**
3. Elegir: **LobbyUI → OnSearchClicked**

## Puntos clave

1. **`public` en los métodos** — para que aparezcan en el dropdown de OnClick()

2. **`async void`** — permite usar `await` en métodos de eventos (OnClick)

3. **Las referencias se asignan en Inspector** — no por código

4. **`TMP_InputField` y `TMP_Text`** — requieren `using TMPro;`

## Errores comunes

| Error | Causa | Solución |
|-------|-------|----------|
| No aparece el método en OnClick | El método no es `public` | Agregar `public` |
| NullReferenceException | Falta asignar referencias en Inspector | Arrastrar los objetos |
| "LobbyManager.Instance is null" | Falta OnlineServicesInitializer | Agregarlo al NetworkManager |
| El texto no cambia | Referencia a StatusText no asignada | Verificar en Inspector |
