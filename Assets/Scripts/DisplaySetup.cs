using UnityEngine;

/// <summary>
/// Milestone 3/4 phone-display housekeeping: keep the screen awake (Discord is
/// broadcasting it), hide system bars, optionally force landscape.
/// </summary>
public class DisplaySetup : MonoBehaviour
{
    // SDK default orientation is portrait (XREAL requirement); we flip to
    // landscape at runtime AFTER XR init. If the glasses render path breaks on
    // hardware with this on, turn it off and we revisit milestone 3.
    [SerializeField] bool m_ForceLandscape = true;

    void Start()
    {
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        if (m_ForceLandscape)
            Screen.orientation = ScreenOrientation.LandscapeLeft;

        HideSystemBars();
    }

    void OnApplicationFocus(bool focused)
    {
        if (focused)
            HideSystemBars(); // Android restores bars after app switches
    }

    static void HideSystemBars()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
            {
                using var window = activity.Call<AndroidJavaObject>("getWindow");
                using var decor = window.Call<AndroidJavaObject>("getDecorView");
                // IMMERSIVE_STICKY | HIDE_NAVIGATION | FULLSCREEN | the layout-stable trio
                decor.Call("setSystemUiVisibility", 0x1000 | 0x2 | 0x4 | 0x100 | 0x200 | 0x400);
            }));
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[DisplaySetup] Hiding system bars failed: {e.Message}");
        }
#endif
    }
}
