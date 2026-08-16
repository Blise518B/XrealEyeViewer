using System.Collections;
using Unity.XR.XREAL;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Management;

/// <summary>
/// The heart of the app: XREAL Eye feed onto a fullscreen RawImage (phone
/// display), with session bring-up, feed watchdog, unplug handling and
/// restart-based recovery. YUV->RGB happens in Materials/YUVToRGB.mat
/// (XrealApp/YUVToRGB shader); this script only binds the SDK's three plane
/// textures and fits the aspect.
/// </summary>
public class EyeCameraView : MonoBehaviour
{
    [SerializeField] RawImage m_Image;      // material must be the YUVToRGB material
    [SerializeField] Text m_StatusText;     // small corner text, hidden while streaming
    [SerializeField] Button m_ReconnectButton; // shown with the status text; full session teardown + retry
    [SerializeField] EventLog m_EventLog;   // terminal-style telemetry, visible while not streaming

    XREALRGBCameraTexture m_Camera;
    bool m_Bound;
    Vector2Int m_BoundResolution;
    float m_NextRetryTime;
    int m_ConsecutiveFailures;
    float m_LastFrameTime;
    float m_NotStreamingSince = -1f;
    bool m_StuckNoticeShown;
    int m_AspectMode; // 0 = fit (letterbox), 1 = fill (crop), 2 = 16:9 source crop, 3 = stretch

    public const string AspectPrefKey = "AspectMode";
    public static readonly string[] AspectModeNames = { "Fit", "Fill", "16:9", "Stretch" };

    // The SDK's own unplug event can take ~20s to arrive; a stalled frame stream
    // is the fastest reliable signal that the glasses are gone.
    const float FeedTimeout = 3f;

    // After this long without a frame, connecting is realistically stuck and the
    // user should power-cycle the whole chain.
    const float StuckTimeout = 30f;

    const string StuckNotice = "Not connecting. To recover:\n1. Kill this app   2. Unplug the glasses\n3. Plug them back in   4. Launch the app";

    void Start()
    {
        // XREAL quirk: plug/unplug of the Eye module arrives via a global glasses
        // event, not through the capture object.
        XREALCallbackHandler.OnXREALGlassesRGBCameraPlugState += OnPlugState;
        XREALCallbackHandler.OnXREALGlassesDisconnect += OnGlassesDisconnect;
        XREALCallbackHandler.OnXREALGlassesWearingState += OnWearingState;
        XREALCallbackHandler.OnXREALError += OnXREALErrorEvent;
        if (m_ReconnectButton != null)
            m_ReconnectButton.onClick.AddListener(ForceReconnect);
        m_AspectMode = PlayerPrefs.GetInt(AspectPrefKey, 0);
        EventLog.Log("App started");
        SetStatus("Loading…");
        // Don't init synchronously here: InitializeLoaderSync blocks the main
        // thread ~10 s, and doing it before the first frame renders means the
        // user stares at a blank screen after the splash. Render the UI first.
        m_NextRetryTime = Time.unscaledTime + 15f; // keep Update() out of the way
        StartCoroutine(BootThenConnect());
    }

    IEnumerator BootThenConnect()
    {
        yield return null;
        yield return null; // two rendered frames -> "Loading…" + log are on screen
        SetStatus("Connecting to glasses… (takes ~10 s)");
        yield return null;
        TryStartCapture();
    }

    public void SetAspectMode(int mode)
    {
        m_AspectMode = Mathf.Clamp(mode, 0, AspectModeNames.Length - 1);
        PlayerPrefs.SetInt(AspectPrefKey, m_AspectMode);
        if (m_Bound)
            FitAspect(m_BoundResolution);
    }

    public int GetAspectMode() => m_AspectMode;

    void OnWearingState(XREALWearingStatus state)
    {
        // Wear sensor: glasses sleep when laid down — the usual cause of "won't
        // reconnect until I pick them up".
        EventLog.Log(state == XREALWearingStatus.PUT_ON
            ? "Glasses put on (awake)"
            : "Glasses taken off (they may go to sleep)");
    }

    void OnXREALErrorEvent(XREALErrorCode code, string message)
    {
        EventLog.Log($"SDK error: {code} {message}");
    }

    /// <summary>
    /// Reconnect = restart the app process. Soft session re-init after a hard
    /// unplug wedges XREAL's native state on Android 16 and never recovers
    /// (verified on device); a fresh process is the one path that always works.
    /// The restart itself is the button's visual feedback.
    /// </summary>
    public void ForceReconnect()
    {
        Debug.Log("[EyeCameraView] ForceReconnect -> app restart");
        SetStatus("Restarting…");
        if (m_Camera != null && m_Camera.IsCapturing)
            m_Camera.StopCapture();
#if UNITY_ANDROID && !UNITY_EDITOR
        // ProcessPhoenix pattern: queue a fresh launch of ourselves, then die.
        // AMS holds the start request and spawns a new process for it.
        using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
        using var pm = activity.Call<AndroidJavaObject>("getPackageManager");
        string pkg = activity.Call<string>("getPackageName");
        using var intent = pm.Call<AndroidJavaObject>("getLaunchIntentForPackage", pkg);
        intent.Call<AndroidJavaObject>("addFlags", 0x10000000 | 0x00008000).Dispose(); // NEW_TASK | CLEAR_TASK
        activity.Call("startActivity", intent);
        using var process = new AndroidJavaClass("android.os.Process");
        process.CallStatic("killProcess", process.CallStatic<int>("myPid"));
#else
        // Editor fallback: soft re-init.
        var manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
        if (manager != null && manager.activeLoader != null)
            manager.DeinitializeLoader();
        m_Bound = false;
        m_ConsecutiveFailures = 0;
        m_NextRetryTime = 0f;
#endif
    }

    void OnDestroy()
    {
        XREALCallbackHandler.OnXREALGlassesRGBCameraPlugState -= OnPlugState;
        XREALCallbackHandler.OnXREALGlassesDisconnect -= OnGlassesDisconnect;
        XREALCallbackHandler.OnXREALGlassesWearingState -= OnWearingState;
        XREALCallbackHandler.OnXREALError -= OnXREALErrorEvent;
        if (m_Camera != null)
        {
            m_Camera.OnRGBCameraUpdate -= OnCameraFrame;
            if (m_Camera.IsCapturing)
                m_Camera.StopCapture();
        }
    }

    void OnCameraFrame()
    {
        m_LastFrameTime = Time.unscaledTime;
    }

    void OnApplicationPause(bool paused)
    {
        // unscaledTime jumps over the whole pause on resume; without this reset
        // the watchdog and stuck-notice would fire instantly after backgrounding
        // (e.g. while setting up the Discord share).
        if (!paused)
        {
            m_LastFrameTime = Time.unscaledTime;
            m_NotStreamingSince = -1f;
        }
    }

    void Update()
    {
        // Capture start can fail while the Eye is absent -> retry quietly.
        if ((m_Camera == null || !m_Camera.IsCapturing) && Time.unscaledTime >= m_NextRetryTime)
            TryStartCapture();

        // Stuck detection: too long without streaming -> tell the user the
        // recovery ritual (kill app, unplug, replug, relaunch).
        if (m_Bound)
        {
            m_NotStreamingSince = -1f;
            m_StuckNoticeShown = false;
        }
        else
        {
            if (m_NotStreamingSince < 0f)
                m_NotStreamingSince = Time.unscaledTime;
            if (!m_StuckNoticeShown && Time.unscaledTime - m_NotStreamingSince > StuckTimeout)
            {
                m_StuckNoticeShown = true;
                EventLog.Log("Connection stuck for 30s — manual power-cycle needed");
                SetStatus(StuckNotice);
            }
        }

        if (m_Camera == null || !m_Camera.IsCapturing)
            return;

        // Frame watchdog: a stalled stream means the glasses are gone, long
        // before the SDK's unplug event says so.
        if (m_Bound && Time.unscaledTime - m_LastFrameTime > FeedTimeout)
        {
            Debug.Log("[EyeCameraView] Feed stalled -> treating as disconnected");
            m_Camera.StopCapture();
            m_Bound = false;
            m_Image.enabled = false;
            SetStatus("Camera feed lost — tap Reconnect");
            return;
        }

        var planes = m_Camera.GetYUVFormatTextures();
        if (planes[0] == null)
            return;

        var resolution = m_Camera.GetResolution();
        if (!m_Bound || resolution != m_BoundResolution)
        {
            // Textures are created once by the SDK and reused, so bind once
            // (the sample rebinds every frame; that's redundant work).
            m_Image.texture = planes[0];
            m_Image.material.SetTexture("_UTex", planes[1]);
            m_Image.material.SetTexture("_VTex", planes[2]);
            m_Image.enabled = true;
            m_Bound = true;
            m_BoundResolution = resolution;
            m_LastFrameTime = Time.unscaledTime;
            m_StuckNoticeShown = false;
            FitAspect(resolution);
            EventLog.Log($"Streaming {resolution.x}x{resolution.y}");
            SetStatus(null);
        }
    }

    void TryStartCapture()
    {
        m_NextRetryTime = Time.unscaledTime + 2f;

        // Session-only SDK bring-up. InitializeLoaderSync() runs XREALXRLoader.
        // Initialize(), which calls the native CreateSession() the camera API needs
        // (StartRGBCameraDataCapture null-derefs without it — verified on device).
        // StartSubsystems() is deliberately NEVER called: that would start the XR
        // display subsystem, whose swapchain code null-derefs on Android 16
        // (exact mechanism unknown; XREAL's own compatibility warning). The
        // patched SDK also can't create that subsystem — see sdk-patches/.
        var manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
        if (manager != null && manager.activeLoader == null)
        {
            EventLog.Log("Initializing XREAL session (CreateSession)…");
            manager.InitializeLoaderSync();
            EventLog.Log(manager.activeLoader != null
                ? "Session created"
                : "Session init FAILED (glasses not reachable)");
        }
        if (manager == null || manager.activeLoader == null)
        {
            if (!m_StuckNoticeShown)
                SetStatus("XREAL session unavailable — glasses connected?");
            return;
        }

        if (m_Camera == null)
        {
            m_Camera = XREALRGBCameraTexture.CreateSingleton();
            m_Camera.OnRGBCameraUpdate += OnCameraFrame;
        }
        m_LastFrameTime = Time.unscaledTime; // grace period for the watchdog
        EventLog.Log("Starting RGB camera capture…");
        if (!m_Camera.StartCapture())
        {
            m_ConsecutiveFailures++;
            EventLog.Log($"Capture start failed (attempt {m_ConsecutiveFailures})");
            if (!m_StuckNoticeShown)
                SetStatus("XREAL Eye not detected — tap Reconnect");
            // Sleeping glasses never come back from StartCapture retries alone;
            // periodically tear the whole session down so the next retry
            // re-creates it (same thing the Reconnect button does).
            if (m_ConsecutiveFailures % 4 == 0 && manager.activeLoader != null)
            {
                EventLog.Log("Tearing session down for a fresh reconnect");
                // Also destroy the SDK's camera singleton so the next cycle gets a
                // brand-new capture object — its native handles wedge after unplug
                // (NativeRGBCamera+Start keeps failing on the old instance).
                if (m_Camera != null)
                {
                    m_Camera.OnRGBCameraUpdate -= OnCameraFrame;
                    Destroy(m_Camera.gameObject);
                    m_Camera = null;
                }
                manager.DeinitializeLoader();
            }
        }
        else
        {
            m_ConsecutiveFailures = 0;
            EventLog.Log("Capture running, waiting for first frame…");
        }
    }

    void OnPlugState(XREALRGBCameraPlugState state)
    {
        Debug.Log($"[EyeCameraView] PlugState: {state}");
        if (state == XREALRGBCameraPlugState.PLUGOUT)
        {
            if (m_Camera != null && m_Camera.IsCapturing)
                m_Camera.StopCapture();
            m_Bound = false;
            m_Image.enabled = false;
            SetStatus("XREAL Eye unplugged");
        }
        else if (state == XREALRGBCameraPlugState.PLUGIN)
        {
            TryStartCapture();
        }
    }

    void OnGlassesDisconnect(XREALGlassesDisconnectReason reason)
    {
        Debug.Log($"[EyeCameraView] Glasses disconnect: {reason}");
        if (m_Camera != null && m_Camera.IsCapturing)
            m_Camera.StopCapture(); // lets the retry loop take over
        m_Bound = false;
        m_Image.enabled = false;
        SetStatus("Glasses disconnected — tap Reconnect after replugging");
    }

    /// <summary>
    /// Display modes that never distort (except Stretch): ratio changes are done
    /// by CROPPING THE SOURCE via uvRect — resizing the quad alone would only
    /// squeeze pixels, not add or remove field of view.
    /// </summary>
    void FitAspect(Vector2Int resolution)
    {
        var parent = (RectTransform)m_Image.rectTransform.parent;
        Vector2 screen = parent.rect.size;
        float srcRatio = (float)resolution.x / resolution.y;

        m_Image.uvRect = new Rect(0f, 0f, 1f, 1f);

        switch (m_AspectMode)
        {
            case 1: // Fill: cover the screen with the full frame, crop overflow
            {
                float scale = Mathf.Max(screen.x / resolution.x, screen.y / resolution.y);
                m_Image.rectTransform.sizeDelta = new Vector2(resolution.x, resolution.y) * scale;
                break;
            }
            case 2: // 16:9: crop the SOURCE to 16:9 (discarding edges), letterbox on screen
            {
                const float target = 16f / 9f;
                if (srcRatio > target) // source wider -> cut left/right
                {
                    float w = target / srcRatio;
                    m_Image.uvRect = new Rect((1f - w) * 0.5f, 0f, w, 1f);
                }
                else if (srcRatio < target) // source taller -> cut top/bottom
                {
                    float h = srcRatio / target;
                    m_Image.uvRect = new Rect(0f, (1f - h) * 0.5f, 1f, h);
                }
                float scale169 = Mathf.Min(screen.x / target, screen.y / 1f);
                m_Image.rectTransform.sizeDelta = new Vector2(target, 1f) * scale169;
                break;
            }
            case 3: // Stretch: fullscreen, distortion accepted
                m_Image.rectTransform.sizeDelta = screen;
                break;
            default: // Fit: entire frame visible, letterboxed, undistorted
            {
                float scale = Mathf.Min(screen.x / resolution.x, screen.y / resolution.y);
                m_Image.rectTransform.sizeDelta = new Vector2(resolution.x, resolution.y) * scale;
                break;
            }
        }
        EventLog.Log($"Aspect {AspectModeNames[m_AspectMode]} (camera {resolution.x}x{resolution.y}, ratio {srcRatio:0.00})");
    }

    void SetStatus(string message)
    {
        bool show = !string.IsNullOrEmpty(message);
        if (m_StatusText != null)
        {
            m_StatusText.gameObject.SetActive(show);
            m_StatusText.text = message ?? string.Empty;
        }
        if (m_ReconnectButton != null)
            m_ReconnectButton.gameObject.SetActive(show);
        if (m_EventLog != null)
            m_EventLog.SetVisible(show); // telemetry lives with the status UI
    }
}
