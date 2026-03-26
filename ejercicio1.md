# Ejercicio 1 — OnlineServicesInitializer (20 min)

## Objetivo

Crear un script que **inicialice automáticamente** los managers necesarios para el sistema online.

## El problema

Los managers `RelayManager` y `LobbyManager` usan **Singleton** — accesibles desde cualquier lado con `RelayManager.Instance`. Pero alguien tiene que crearlos primero. Si no existen cuando intentamos usarlos → `NullReferenceException`.

**Tu tarea**: Crear `OnlineServicesInitializer.cs` que en el `Awake()` cree estos managers automáticamente si no existen.

## Lo que tiene que hacer el script

1. Tener dos variables configurables en el Inspector:
   - `autoCreateManagers` (bool) — si crear o no los managers
   - `enableDebugConsole` (bool) — si crear o no la consola de debug

2. En `Awake()`:
   - Si `autoCreateManagers` es false, no hacer nada
   - Verificar si `RelayManager.Instance` es `null` → si es null, crearlo
   - Verificar si `LobbyManager.Instance` es `null` → si es null, crearlo
   - Si `enableDebugConsole` es true y no existe `DebugConsole`, crearlo

3. Usar `DontDestroyOnLoad()` para que no se destruyan al cambiar de escena

4. Poner logs para saber qué se creó: `Debug.Log("[Init] RelayManager creado.");`

## Pistas

**Crear un GameObject con un componente por código:**
```csharp
var go = new GameObject("NombreDelObjeto");
go.AddComponent<MiScript>();
DontDestroyOnLoad(go);
```

**Verificar si un singleton existe:**
```csharp
if (RelayManager.Instance == null)
{
    // No existe, crearlo
}
```

**Para DebugConsole** (no tiene `.Instance`, hay que buscarlo):
```csharp
if (FindObjectOfType<DebugConsole>() == null)
{
    // No existe ninguno en la escena
}
```

## Cómo probarlo

1. Crear el script en `Assets/Scripts/Network/`
2. Agregarlo al **NetworkManager** en la escena
3. Dar Play
4. Deberían aparecer en Hierarchy: `RelayManager`, `LobbyManager`, `DebugConsole`
5. En Console deberían verse los logs de creación

---

**¡A trabajar! Tienen 20 minutos. Si se traban, levanten la mano.**
