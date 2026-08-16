using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Terminal-style rolling event log, shown whenever the feed is not streaming.
/// Sources: explicit EventLog.Log() calls plus every XREAL/XR-related Unity log
/// line (the SDK's C# side logs each lifecycle step, which is most of the useful
/// telemetry — native-only logcat lines are not visible from managed code).
/// </summary>
public class EventLog : MonoBehaviour
{
    [SerializeField] Text m_Text;
    [SerializeField] Button m_CopyButton; // copies the FULL session history, not just the visible tail

    const int MaxLines = 24;
    const int MaxHistory = 500;
    const int MaxLineChars = 110;
    static readonly ConcurrentQueue<string> s_Pending = new ConcurrentQueue<string>();

    readonly List<string> m_Lines = new List<string>();
    readonly List<string> m_History = new List<string>();
    readonly StringBuilder m_Builder = new StringBuilder();
    bool m_Dirty;

    public static void Log(string message)
    {
        Enqueue($"[{DateTime.Now:HH:mm:ss}] {Truncate(message)}");
    }

    void Awake()
    {
        // Terminal look if the OS has a monospace face; graceful fallback if not.
        var mono = Font.CreateDynamicFontFromOSFont("monospace", 22);
        if (mono != null && m_Text != null)
            m_Text.font = mono;
        if (m_CopyButton != null)
            m_CopyButton.onClick.AddListener(CopyToClipboard);
        Application.logMessageReceivedThreaded += OnUnityLog;
    }

    public void CopyToClipboard()
    {
        GUIUtility.systemCopyBuffer = string.Join("\n", m_History);
        Log($"Copied {m_History.Count} log lines to clipboard");
    }

    void OnDestroy()
    {
        Application.logMessageReceivedThreaded -= OnUnityLog;
    }

    static void OnUnityLog(string condition, string stackTrace, LogType type)
    {
        bool relevant = type == LogType.Error || type == LogType.Exception
            || condition.Contains("XREAL") || condition.Contains("[XR]")
            || condition.Contains("EyeCameraView") || condition.Contains("RGBCamera");
        if (!relevant)
            return;
        string prefix = (type == LogType.Error || type == LogType.Exception) ? "ERR " : "";
        Enqueue($"[{DateTime.Now:HH:mm:ss}] {prefix}{Truncate(condition)}");
    }

    static void Enqueue(string line)
    {
        s_Pending.Enqueue(line);
        // Bound the queue while the panel is hidden (no Update draining it).
        while (s_Pending.Count > 100)
            s_Pending.TryDequeue(out _);
    }

    static string Truncate(string s)
    {
        s = s.Replace('\n', ' ');
        return s.Length <= MaxLineChars ? s : s.Substring(0, MaxLineChars) + "…";
    }

    public void SetVisible(bool visible)
    {
        gameObject.SetActive(visible);
    }

    void Update()
    {
        while (s_Pending.TryDequeue(out string line))
        {
            m_Lines.Add(line);
            if (m_Lines.Count > MaxLines)
                m_Lines.RemoveAt(0);
            m_History.Add(line);
            if (m_History.Count > MaxHistory)
                m_History.RemoveAt(0);
            m_Dirty = true;
        }
        if (m_Dirty && m_Text != null)
        {
            m_Builder.Clear();
            foreach (var l in m_Lines)
                m_Builder.AppendLine(l);
            m_Text.text = m_Builder.ToString();
            m_Dirty = false;
        }
    }
}
