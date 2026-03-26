using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Consola de debug visible en builds.
/// Muestra los logs de Unity en una ventana en pantalla.
/// Presiona ` (backtick) o F12 para mostrar/ocultar.
/// </summary>
public class DebugConsole : MonoBehaviour
{
    private static DebugConsole instance;

    [Header("Settings")]
    [SerializeField] private int maxLines = 30;
    [SerializeField] private KeyCode toggleKey = KeyCode.F12;
    [SerializeField] private bool showOnStart = true;

    private List<LogEntry> logs = new List<LogEntry>();
    private Vector2 scrollPosition;
    private bool isVisible = true;
    private bool showErrors = true;
    private bool showWarnings = true;
    private bool showLogs = true;

    // Estilos
    private GUIStyle boxStyle;
    private GUIStyle logStyle;
    private GUIStyle warningStyle;
    private GUIStyle errorStyle;
    private GUIStyle buttonStyle;
    private bool stylesInitialized = false;

    private struct LogEntry
    {
        public string message;
        public LogType type;
        public string stackTrace;
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);

        isVisible = showOnStart;
    }

    private void OnEnable()
    {
        Application.logMessageReceived += HandleLog;
    }

    private void OnDisable()
    {
        Application.logMessageReceived -= HandleLog;
    }

    private void HandleLog(string message, string stackTrace, LogType type)
    {
        // Solo mostrar logs relevantes (Relay, Lobby, Network)
        bool isRelevant = message.Contains("[Relay]") || 
                          message.Contains("[Lobby]") || 
                          message.Contains("[Network") ||
                          type == LogType.Error ||
                          type == LogType.Exception;

        if (!isRelevant && type == LogType.Log) return;

        logs.Add(new LogEntry
        {
            message = message,
            type = type,
            stackTrace = stackTrace
        });

        // Limitar cantidad de logs
        while (logs.Count > maxLines)
        {
            logs.RemoveAt(0);
        }

        // Auto-scroll al final
        scrollPosition.y = float.MaxValue;
    }

    private void Update()
    {
        // Toggle con F12 o backtick
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        
        if (keyboard.f12Key.wasPressedThisFrame || keyboard.backquoteKey.wasPressedThisFrame)
        {
            isVisible = !isVisible;
        }
    }

    private void InitStyles()
    {
        if (stylesInitialized) return;

        boxStyle = new GUIStyle(GUI.skin.box);
        boxStyle.normal.background = MakeTexture(2, 2, new Color(0, 0, 0, 0.85f));

        logStyle = new GUIStyle(GUI.skin.label);
        logStyle.normal.textColor = Color.white;
        logStyle.fontSize = 12;
        logStyle.wordWrap = true;

        warningStyle = new GUIStyle(logStyle);
        warningStyle.normal.textColor = Color.yellow;

        errorStyle = new GUIStyle(logStyle);
        errorStyle.normal.textColor = new Color(1f, 0.4f, 0.4f);

        buttonStyle = new GUIStyle(GUI.skin.button);
        buttonStyle.fontSize = 11;

        stylesInitialized = true;
    }

    private Texture2D MakeTexture(int width, int height, Color color)
    {
        Color[] pixels = new Color[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
        Texture2D tex = new Texture2D(width, height);
        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private void OnGUI()
    {
        if (!isVisible) return;

        InitStyles();

        // Ventana en la parte inferior derecha
        float width = 500;
        float height = 300;
        float x = Screen.width - width - 10;
        float y = Screen.height - height - 10;

        Rect windowRect = new Rect(x, y, width, height);
        GUI.Box(windowRect, "", boxStyle);

        GUILayout.BeginArea(new Rect(x + 5, y + 5, width - 10, height - 10));

        // Header con filtros
        GUILayout.BeginHorizontal();
        GUILayout.Label("Debug Console", GUILayout.Width(100));

        Color oldColor = GUI.backgroundColor;

        GUI.backgroundColor = showLogs ? Color.green : Color.gray;
        if (GUILayout.Button("Log", buttonStyle, GUILayout.Width(50)))
            showLogs = !showLogs;

        GUI.backgroundColor = showWarnings ? Color.yellow : Color.gray;
        if (GUILayout.Button("Warn", buttonStyle, GUILayout.Width(50)))
            showWarnings = !showWarnings;

        GUI.backgroundColor = showErrors ? Color.red : Color.gray;
        if (GUILayout.Button("Error", buttonStyle, GUILayout.Width(50)))
            showErrors = !showErrors;

        GUI.backgroundColor = oldColor;

        GUILayout.FlexibleSpace();

        if (GUILayout.Button("Clear", buttonStyle, GUILayout.Width(50)))
            logs.Clear();

        if (GUILayout.Button("X", buttonStyle, GUILayout.Width(25)))
            isVisible = false;

        GUILayout.EndHorizontal();

        GUILayout.Space(5);

        // Área de logs con scroll
        scrollPosition = GUILayout.BeginScrollView(scrollPosition, GUILayout.Height(height - 45));

        foreach (var log in logs)
        {
            // Filtrar por tipo
            if (log.type == LogType.Log && !showLogs) continue;
            if (log.type == LogType.Warning && !showWarnings) continue;
            if ((log.type == LogType.Error || log.type == LogType.Exception) && !showErrors) continue;

            GUIStyle style = logStyle;
            if (log.type == LogType.Warning) style = warningStyle;
            if (log.type == LogType.Error || log.type == LogType.Exception) style = errorStyle;

            GUILayout.Label(log.message, style);
        }

        GUILayout.EndScrollView();
        GUILayout.EndArea();

        // Indicador cuando está oculto
        if (!isVisible)
        {
            GUI.Label(new Rect(Screen.width - 150, Screen.height - 25, 140, 20), 
                "F12: Show Console", logStyle);
        }
    }
}
