# Ejercicio 2 — UI de Lobby con Canvas (20 min)

## Objetivo

Crear una interfaz gráfica usando el sistema de UI de Unity (Canvas + Buttons) para conectarse a partidas online.

**NO vamos a programar la lógica** — eso ya está en `LobbyManager`. Solo vamos a crear la UI y conectar los botones.

## Resultado esperado

Una pantalla con:
- Un campo para escribir tu nombre
- Botón "Crear Partida"
- Botón "Buscar Partidas"  
- Un Text que muestre el estado ("Conectando...", "Creado!", etc.)

---

## Paso 1: Crear el Canvas (2 min)

1. Click derecho en Hierarchy → `UI → Canvas`
2. Seleccionar el Canvas, en Inspector cambiar:
   - `Render Mode`: **Screen Space - Overlay**
3. Click derecho en Canvas → `UI → Panel`
4. Renombrar el Panel a `LobbyPanel`

---

## Paso 2: Agregar elementos UI (5 min)

Dentro de `LobbyPanel`, crear estos elementos (click derecho → UI):

### 2.1 Título
- `UI → Text - TextMeshPro` (si pide importar TMP, dale Import)
- Renombrar a `TitleText`
- En el texto poner: **"MOBA Online"**
- Hacerlo más grande (font size 36)

### 2.2 Campo de nombre
- `UI → InputField - TextMeshPro`
- Renombrar a `NameInput`
- En el placeholder poner: "Tu nombre..."

### 2.3 Botón Crear
- `UI → Button - TextMeshPro`
- Renombrar a `CreateButton`
- Cambiar el texto del hijo a: **"Crear Partida"**

### 2.4 Botón Buscar
- `UI → Button - TextMeshPro`  
- Renombrar a `SearchButton`
- Cambiar el texto a: **"Buscar Partidas"**

### 2.5 Texto de estado
- `UI → Text - TextMeshPro`
- Renombrar a `StatusText`
- Poner texto inicial: "Listo para conectar"
- Hacerlo más chico (font size 18)

### Acomodar los elementos

Usa el RectTransform para posicionarlos uno debajo del otro. No tiene que quedar perfecto, solo que se vean todos.

---

## Paso 3: Crear el script conector (8 min)

Crear `Assets/Scripts/Network/LobbyUI.cs`:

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

---

## Paso 4: Conectar todo (5 min)

### 4.1 Agregar el script
1. Seleccionar el `LobbyPanel`
2. `Add Component → LobbyUI`

### 4.2 Asignar referencias en el Inspector
En el componente `LobbyUI`:
- Arrastrar `NameInput` al campo "Name Input"
- Arrastrar `StatusText` al campo "Status Text"

### 4.3 Conectar los botones (¡IMPORTANTE!)

**Para el botón "Crear Partida":**
1. Seleccionar `CreateButton`
2. En Inspector, buscar el componente **Button**
3. En la sección **On Click ()**, hacer click en **+**
4. Arrastrar el `LobbyPanel` al campo "None (Object)"
5. En el dropdown, elegir: `LobbyUI → OnCreateClicked`

**Para el botón "Buscar Partidas":**
1. Seleccionar `SearchButton`
2. En **On Click ()**, hacer click en **+**
3. Arrastrar el `LobbyPanel`
4. Elegir: `LobbyUI → OnSearchClicked`

---

## Paso 5: Probar

1. **Desactivar el NetworkUI viejo** (si lo tienen):
   - Buscar el componente `NetworkUI` en el NetworkManager
   - Desactivarlo (quitar el checkbox)

2. Dar Play

3. Probar:
   - Escribir un nombre
   - Click en "Crear Partida" → debería mostrar "¡Partida creada! Código: XXXXXX"
   - Click en "Buscar Partidas" → debería mostrar cuántas encontró

---

## Pistas si algo no funciona

| Problema | Solución |
|----------|----------|
| "Object reference not set" | Verificar que arrastraste los elementos a los campos del Inspector |
| El botón no hace nada | Verificar que agregaste la función en OnClick() |
| Error de LobbyManager | Asegurar que `OnlineServicesInitializer` está en la escena |
| No aparece el Canvas | Verificar que el Canvas está activo y en Render Mode "Screen Space - Overlay" |

---

**¡A trabajar! Tienen 20 minutos.**
