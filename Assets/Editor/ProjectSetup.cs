using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.XR.XREAL;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

/// <summary>
/// One-shot project configuration, runnable headless:
///   Unity.exe -batchmode -quit -executeMethod ProjectSetup.Apply
/// Values mirror what XREALProjectValidator (in the SDK package) checks for,
/// so the SDK's own validation passes without manual editor clicks.
/// </summary>
public static class ProjectSetup
{
    public static void Apply()
    {
        // ---- Identity ----
        PlayerSettings.companyName = "Blise";
        PlayerSettings.productName = "Eye Viewer"; // home-screen label; package id is the identity
        PlayerSettings.bundleVersion = "1.0.0";    // compared against GitHub release tags (vX.Y.Z)
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.blise.xrealeyeviewer");
        ApplyIcons();

        // ---- Android settings required by the XREAL SDK validator ----
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
        PlayerSettings.colorSpace = ColorSpace.Linear;

        // SDK docs mandate portrait; the glasses render path assumes it.
        // Fullscreen-landscape presentation on the phone is a milestone-3 decision.
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;

        // XREAL requirement: MT rendering must be OFF whenever overlay content
        // (anything on the phone display while XR runs — incl. the SDK's virtual
        // controller) exists. With it ON, the overlay swapchain creation
        // null-derefs in libnr_api (verified on device: SIGSEGV in
        // NRSwapchainCreateEx ~21s after launch, when the phone-display layer
        // comes up).
        PlayerSettings.SetMobileMTRendering(BuildTargetGroup.Android, false);

        // SDK docs: VSync "Don't Sync" (glasses compositor paces frames, not the phone display).
        for (int i = 0; i < QualitySettings.names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.vSyncCount = 0;
        }

        // Activates the XREAL_NO_DISPLAY patch inside the vendored SDK tarball
        // (see XREALXRLoader.cs there): the XR display subsystem is never created,
        // which is the only way to keep the Android-16-crashing native display path
        // fully unreachable. com.xreal.xr.orig.tar.gz is the pristine SDK.
        var android = UnityEditor.Build.NamedBuildTarget.Android;
        string defines = PlayerSettings.GetScriptingDefineSymbols(android);
        if (!defines.Contains("XREAL_NO_DISPLAY"))
            PlayerSettings.SetScriptingDefineSymbols(android, string.IsNullOrEmpty(defines) ? "XREAL_NO_DISPLAY" : defines + ";XREAL_NO_DISPLAY");

        ConfigureXREALSettings();
        EnableXRLoader();
        CreateMainScene();

        AssetDatabase.SaveAssets();
        Debug.Log("[ProjectSetup] Apply complete");
    }

    static void ApplyIcons()
    {
        var bg = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Icons/icon_bg.png");
        var fg = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Icons/icon_fg.png");
        var legacy = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Icons/icon_legacy.png");
        if (bg == null || fg == null || legacy == null)
        {
            Debug.LogWarning("[ProjectSetup] Icon textures missing, skipping icon setup");
            return;
        }

        var adaptive = PlayerSettings.GetPlatformIcons(BuildTargetGroup.Android, UnityEditor.Android.AndroidPlatformIconKind.Adaptive);
        foreach (var icon in adaptive)
            icon.SetTextures(bg, fg); // layer 0 = background, layer 1 = foreground
        PlayerSettings.SetPlatformIcons(BuildTargetGroup.Android, UnityEditor.Android.AndroidPlatformIconKind.Adaptive, adaptive);

        var round = PlayerSettings.GetPlatformIcons(BuildTargetGroup.Android, UnityEditor.Android.AndroidPlatformIconKind.Round);
        foreach (var icon in round)
            icon.SetTextures(legacy);
        PlayerSettings.SetPlatformIcons(BuildTargetGroup.Android, UnityEditor.Android.AndroidPlatformIconKind.Round, round);

        var legacyKind = PlayerSettings.GetPlatformIcons(BuildTargetGroup.Android, UnityEditor.Android.AndroidPlatformIconKind.Legacy);
        foreach (var icon in legacyKind)
            icon.SetTextures(legacy);
        PlayerSettings.SetPlatformIcons(BuildTargetGroup.Android, UnityEditor.Android.AndroidPlatformIconKind.Legacy, legacyKind);
        Debug.Log("[ProjectSetup] Icons assigned");
    }

    static void ConfigureXREALSettings()
    {
        if (!EditorBuildSettings.TryGetConfigObject(XREALSettings.k_SettingsKey, out XREALSettings settings) || settings == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/XR"))
                AssetDatabase.CreateFolder("Assets", "XR");
            settings = ScriptableObject.CreateInstance<XREALSettings>();
            AssetDatabase.CreateAsset(settings, "Assets/XR/XREALSettings.asset");
            EditorBuildSettings.AddConfigObject(XREALSettings.k_SettingsKey, settings, true);
        }

        // XREAL quirk: with SupportMultiResume enabled (the default) the SDK's manifest
        // provider STRIPS the MAIN/LAUNCHER intent-filter, making the app launchable only
        // from ControlGlasses. We need a normal phone app so Discord can screen-share it.
        settings.SupportMultiResume = false;

        // No glasses-side input in this app. Also load-bearing on S26U/Android 16:
        // the Controller input source spawns the virtual-controller overlay on the
        // phone display, and that overlay's swapchain creation null-derefs in
        // libnr_api (verified: SIGSEGV in OverlayBase::InitSwapchain). None = no
        // controller subsystem, no overlay, no crash — and the phone display stays
        // free for our own camera canvas.
        settings.InitialInputSource = InputSource.None;

        // The SDK never requests CAMERA itself (Eye frames come through XREAL's native
        // runtime, not the Android camera HAL). Declared anyway: harmless, and removes a
        // variable if capture fails on-device in milestone 2.
        if (!settings.AddtionalPermissions.Contains("CAMERA")) // sic - SDK's field name
            settings.AddtionalPermissions.Add("CAMERA");

        EditorUtility.SetDirty(settings);
    }

    static void EnableXRLoader()
    {
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/XR"))
                AssetDatabase.CreateFolder("Assets", "XR");
            perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
        }

        var android = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
        if (android == null)
        {
            android = ScriptableObject.CreateInstance<XRGeneralSettings>();
            android.name = "Android Settings";
            AssetDatabase.AddObjectToAsset(android, perTarget);
            perTarget.SetSettingsForBuildTarget(BuildTargetGroup.Android, android);

            var manager = ScriptableObject.CreateInstance<XRManagerSettings>();
            manager.name = "Android Providers";
            AssetDatabase.AddObjectToAsset(manager, perTarget);

            var so = new SerializedObject(android);
            so.FindProperty("m_LoaderManagerInstance").objectReferenceValue = manager;
            so.ApplyModifiedProperties();
        }

        // Camera-only architecture (decided after S26U/Android 16 testing): the XR
        // display subsystem is where XREAL's 4KB-aligned libs crash under 16KB
        // page-size emulation, and this product never renders to the glasses anyway.
        // The loader stays assigned (its build processor injects XREALSettings and
        // the manifest bits), but XR is NOT initialized at runtime — the app is a
        // plain 2D Android app that only uses the SDK's RGB camera capture API.
        android.InitManagerOnStart = false;

        bool assigned = XRPackageMetadataStore.AssignLoader(android.Manager, "Unity.XR.XREAL.XREALXRLoader", BuildTargetGroup.Android);
        Debug.Log($"[ProjectSetup] XREAL loader assigned: {assigned}");
        EditorUtility.SetDirty(perTarget);
    }

    // FFmpeg Studio 518 visual language: pure black ground, rounded pills with a
    // thin bright accent outline + accent label; the primary action is the only
    // FILLED bright pill (dark label). Rounded corners come from 9-slice sprites.
    static readonly Color UIDark = new Color(0x0B / 255f, 0x11 / 255f, 0x18 / 255f);

    static Sprite LoadUISprite(string file)
    {
        string path = $"Assets/Icons/{file}";
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer != null && (importer.textureType != TextureImporterType.Sprite || importer.spriteBorder == Vector4.zero))
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteBorder = new Vector4(34f, 34f, 34f, 34f); // 9-slice, preserves the corner radius
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    static UnityEngine.UI.Image MakePanel(Transform parent, string name, Color borderColor)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var fill = go.AddComponent<UnityEngine.UI.Image>();
        fill.sprite = LoadUISprite("ui_fill.png");
        fill.type = UnityEngine.UI.Image.Type.Sliced;
        fill.color = new Color(UIDark.r, UIDark.g, UIDark.b, 0.92f);
        var borderGo = new GameObject("Border");
        borderGo.transform.SetParent(go.transform, false);
        var border = borderGo.AddComponent<UnityEngine.UI.Image>();
        border.sprite = LoadUISprite("ui_border.png");
        border.type = UnityEngine.UI.Image.Type.Sliced;
        border.color = borderColor;
        border.raycastTarget = false;
        var borderRect = border.rectTransform;
        borderRect.anchorMin = Vector2.zero;
        borderRect.anchorMax = Vector2.one;
        borderRect.sizeDelta = Vector2.zero;
        return fill;
    }

    static UnityEngine.UI.Button MakeButton(Transform parent, string name, Color accent, string label,
        Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, int fontSize = 26, bool filled = false)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var image = go.AddComponent<UnityEngine.UI.Image>();
        image.sprite = LoadUISprite("ui_fill.png");
        image.type = UnityEngine.UI.Image.Type.Sliced;
        image.color = filled ? accent : UIDark;
        var button = go.AddComponent<UnityEngine.UI.Button>();
        var colors = button.colors;
        colors.pressedColor = new Color(0.55f, 0.55f, 0.55f);
        colors.highlightedColor = new Color(0.85f, 0.85f, 0.85f);
        colors.fadeDuration = 0.05f;
        button.colors = colors;
        var rect = (RectTransform)go.transform;
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;

        if (!filled)
        {
            var borderGo = new GameObject("Border");
            borderGo.transform.SetParent(go.transform, false);
            var border = borderGo.AddComponent<UnityEngine.UI.Image>();
            border.sprite = LoadUISprite("ui_border.png");
            border.type = UnityEngine.UI.Image.Type.Sliced;
            border.color = accent;
            border.raycastTarget = false;
            var borderRect = border.rectTransform;
            borderRect.anchorMin = Vector2.zero;
            borderRect.anchorMax = Vector2.one;
            borderRect.sizeDelta = Vector2.zero;
        }

        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(go.transform, false);
        var labelText = labelGo.AddComponent<UnityEngine.UI.Text>();
        labelText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        labelText.fontSize = fontSize;
        labelText.fontStyle = FontStyle.Bold;
        labelText.color = filled ? UIDark : accent;
        labelText.alignment = TextAnchor.MiddleCenter;
        labelText.text = label;
        var labelRect = labelText.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.sizeDelta = Vector2.zero;
        return button;
    }

    static void CreateMainScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black; // black = transparent on the glasses' additive display
        camGo.transform.position = Vector3.zero;

        var lightGo = new GameObject("Directional Light");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // Something unmistakable to look at through the glasses.
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "M1 Marker Cube";
        cube.transform.position = new Vector3(0f, 0f, 3f);
        cube.transform.localScale = Vector3.one * 0.5f;
        cube.transform.rotation = Quaternion.Euler(30f, 45f, 0f);

        Directory.CreateDirectory("Assets/Scenes");
        EditorSceneManager.SaveScene(scene, "Assets/Scenes/Main.unity");
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Scenes/Main.unity", true) };
        Debug.Log("[ProjectSetup] Main scene created");
    }

    /// <summary>
    /// Milestone 3: fullscreen phone-display mirror scene. Run once after milestone 2
    /// passes on hardware:
    ///   Unity.exe -batchmode -quit -executeMethod ProjectSetup.CreateFullscreenScene
    /// </summary>
    public static void CreateFullscreenScene()
    {
        // XREAL requirement: Screen Space Overlay content (our phone-side canvas)
        // needs multithreaded rendering off.
        PlayerSettings.SetMobileMTRendering(BuildTargetGroup.Android, false);
        // The whole phone screen gets broadcast — use every pixel.
        PlayerSettings.Android.startInFullscreen = true;
        PlayerSettings.Android.renderOutsideSafeArea = true;

        // Material for the YUV planes (created here so the scene references it and
        // the shader survives build stripping).
        var shader = Shader.Find("XrealApp/YUVToRGB");
        if (shader == null) { Debug.LogError("[ProjectSetup] XrealApp/YUVToRGB shader not found"); EditorApplication.Exit(1); return; }
        var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/YUVToRGB.mat");
        if (mat == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Materials"))
                AssetDatabase.CreateFolder("Assets", "Materials");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, "Assets/Materials/YUVToRGB.mat");
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // XR camera: the glasses see an empty black (= transparent) world in v1.
        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;

        // Phone display: Screen Space Overlay canvas — in XR this renders to the
        // phone screen, not the glasses. That separation is the core mechanism here.
        var canvasGo = new GameObject("PhoneCanvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

        new GameObject("EventSystem",
            typeof(UnityEngine.EventSystems.EventSystem),
            typeof(UnityEngine.EventSystems.StandaloneInputModule));

        var imageGo = new GameObject("Feed");
        imageGo.transform.SetParent(canvasGo.transform, false);
        var image = imageGo.AddComponent<UnityEngine.UI.RawImage>();
        image.material = mat;
        image.color = Color.white;
        image.enabled = false; // enabled by EyeCameraView on the first real frame

        // Transparent fullscreen tap-catcher: BELOW all real UI in the hierarchy,
        // reveals the corner Settings button on any screen tap.
        var tapGo = new GameObject("TapCatcher");
        tapGo.transform.SetParent(canvasGo.transform, false);
        var tapImage = tapGo.AddComponent<UnityEngine.UI.Image>();
        tapImage.color = new Color(0f, 0f, 0f, 0f); // invisible, still raycastable
        var tapButton = tapGo.AddComponent<UnityEngine.UI.Button>();
        tapButton.transition = UnityEngine.UI.Selectable.Transition.None;
        var tapRect = (RectTransform)tapGo.transform;
        tapRect.anchorMin = Vector2.zero;
        tapRect.anchorMax = Vector2.one;
        tapRect.sizeDelta = Vector2.zero;

        var textGo = new GameObject("Status");
        textGo.transform.SetParent(canvasGo.transform, false);
        var text = textGo.AddComponent<UnityEngine.UI.Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 28;
        text.color = new Color(0xFB / 255f, 0xBF / 255f, 0x24 / 255f); // hub amber — warning, never red
        text.alignment = TextAnchor.MiddleCenter;
        text.verticalOverflow = VerticalWrapMode.Overflow; // never clip the notice
        var textRect = text.rectTransform;
        textRect.anchorMin = new Vector2(0.5f, 0f);
        textRect.anchorMax = new Vector2(0.5f, 0f);
        textRect.anchoredPosition = new Vector2(0f, 110f);
        textRect.sizeDelta = new Vector2(1300f, 140f);
        textGo.SetActive(false);

        // Terminal-style telemetry panel: from near the top down to just above
        // the reconnect button, only visible while the feed is not streaming.
        var logFill = MakePanel(canvasGo.transform, "EventLog",
            new Color(0x9A / 255f, 0xA5 / 255f, 0xB3 / 255f, 0.45f)); // dim grey frame
        var logPanelGo = logFill.gameObject;
        var logRect = (RectTransform)logPanelGo.transform;
        logRect.anchorMin = new Vector2(0.03f, 0.36f);
        logRect.anchorMax = new Vector2(0.97f, 0.97f);
        logRect.sizeDelta = Vector2.zero;

        var logTextGo = new GameObject("Lines");
        logTextGo.transform.SetParent(logPanelGo.transform, false);
        var logText = logTextGo.AddComponent<UnityEngine.UI.Text>();
        logText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); // EventLog swaps to OS monospace at runtime
        logText.fontSize = 22;
        logText.color = new Color(0xC8 / 255f, 0xD2 / 255f, 0xDC / 255f);
        logText.alignment = TextAnchor.UpperLeft;
        logText.horizontalOverflow = HorizontalWrapMode.Wrap;
        logText.verticalOverflow = VerticalWrapMode.Truncate;
        var logTextRect = logText.rectTransform;
        logTextRect.anchorMin = Vector2.zero;
        logTextRect.anchorMax = Vector2.one;
        logTextRect.offsetMin = new Vector2(18f, 14f);
        logTextRect.offsetMax = new Vector2(-18f, -14f);

        var copyButton = MakeButton(logPanelGo.transform, "CopyButton",
            new Color(0x4F / 255f, 0x7C / 255f, 1f), "Copy", // hub blue — utility
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-14f, -14f), new Vector2(210f, 84f), 32);

        var eventLog = logPanelGo.AddComponent<EventLog>();
        var logSo = new SerializedObject(eventLog);
        logSo.FindProperty("m_Text").objectReferenceValue = logText;
        logSo.FindProperty("m_CopyButton").objectReferenceValue = copyButton;
        logSo.ApplyModifiedProperties();

        // Reconnect: THE primary action -> the one filled bright pill
        // (FFmpeg Studio 518's START-button role). Restarts the app process.
        var button = MakeButton(canvasGo.transform, "ReconnectButton",
            new Color(0x12 / 255f, 0xA8 / 255f, 0x8B / 255f), "Reconnect",
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), new Vector2(0f, 260f), new Vector2(360f, 96f), 36, filled: true);
        button.gameObject.SetActive(false);

        // Settings: hidden corner button (revealed by tapping the screen) opening
        // a small panel — Copy log + aspect ratio, available also while streaming.
        var grey = new Color(0x9A / 255f, 0xA5 / 255f, 0xB3 / 255f, 0.75f);
        var blue = new Color(0x4F / 255f, 0x7C / 255f, 1f);
        // Bottom-right: the log panel owns the top-right corner (Copy button)
        var settingsButton = MakeButton(canvasGo.transform, "SettingsButton", grey, "Settings",
            new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-14f, 14f), new Vector2(230f, 84f), 32);

        var settingsFill = MakePanel(canvasGo.transform, "SettingsPanelUI",
            new Color(0x9A / 255f, 0xA5 / 255f, 0xB3 / 255f, 0.45f));
        var settingsPanelGo = settingsFill.gameObject;
        var settingsRect = (RectTransform)settingsPanelGo.transform;
        settingsRect.anchorMin = new Vector2(1f, 0f);
        settingsRect.anchorMax = new Vector2(1f, 0f);
        settingsRect.pivot = new Vector2(1f, 0f);
        settingsRect.anchoredPosition = new Vector2(-14f, 110f); // opens upward from the button
        settingsRect.sizeDelta = new Vector2(460f, 480f);

        var copyLogButton = MakeButton(settingsPanelGo.transform, "CopyLog", blue, "Copy log",
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -22f), new Vector2(400f, 92f), 30);
        var aspectButton = MakeButton(settingsPanelGo.transform, "Aspect",
            new Color(0x12 / 255f, 0xA8 / 255f, 0x8B / 255f), "Aspect: Auto",
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -134f), new Vector2(400f, 92f), 30);
        var aboutButton = MakeButton(settingsPanelGo.transform, "About",
            new Color(0xA8 / 255f, 0x77 / 255f, 1f), "About", // hub purple
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -246f), new Vector2(400f, 92f), 30);
        var closeButton = MakeButton(settingsPanelGo.transform, "Close", grey, "Close",
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -358f), new Vector2(400f, 92f), 30);

        // About dialog: centered card with credits + GitHub link
        var aboutFill = MakePanel(canvasGo.transform, "AboutPanel",
            new Color(0xA8 / 255f, 0x77 / 255f, 1f, 0.55f)); // purple frame, matches its section color
        var aboutPanelGo = aboutFill.gameObject;
        var aboutRect = (RectTransform)aboutPanelGo.transform;
        aboutRect.anchorMin = new Vector2(0.5f, 0.5f);
        aboutRect.anchorMax = new Vector2(0.5f, 0.5f);
        aboutRect.anchoredPosition = Vector2.zero;
        aboutRect.sizeDelta = new Vector2(760f, 460f);

        var aboutTextGo = new GameObject("Info");
        aboutTextGo.transform.SetParent(aboutPanelGo.transform, false);
        var aboutText = aboutTextGo.AddComponent<UnityEngine.UI.Text>();
        aboutText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        aboutText.fontSize = 28;
        aboutText.color = new Color(0xC8 / 255f, 0xD2 / 255f, 0xDC / 255f);
        aboutText.alignment = TextAnchor.UpperCenter;
        var aboutTextRect = aboutText.rectTransform;
        aboutTextRect.anchorMin = new Vector2(0f, 0.3f);
        aboutTextRect.anchorMax = new Vector2(1f, 1f);
        aboutTextRect.offsetMin = new Vector2(24f, 0f);
        aboutTextRect.offsetMax = new Vector2(-24f, -28f);

        var gitHubButton = MakeButton(aboutPanelGo.transform, "GitHub", blue, "Open GitHub",
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-190f, 24f), new Vector2(350f, 92f), 30);
        var aboutCloseButton = MakeButton(aboutPanelGo.transform, "CloseAbout", grey, "Close",
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(190f, 24f), new Vector2(350f, 92f), 30);

        // Update banner: top-center, hidden until the checker finds a new release.
        // Filled bright lime = "there's something good here" (START-button energy).
        var updateButton = MakeButton(canvasGo.transform, "UpdateBanner",
            new Color(0xA3 / 255f, 0xE6 / 255f, 0x35 / 255f), "Update available — tap to download",
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(760f, 72f), 28, filled: true);

        var appGo = new GameObject("App");
        var view = appGo.AddComponent<EyeCameraView>();
        var so = new SerializedObject(view);
        so.FindProperty("m_Image").objectReferenceValue = image;
        so.FindProperty("m_StatusText").objectReferenceValue = text;
        so.FindProperty("m_ReconnectButton").objectReferenceValue = button;
        so.FindProperty("m_EventLog").objectReferenceValue = eventLog;
        so.ApplyModifiedProperties();
        appGo.AddComponent<DisplaySetup>();

        var settings = appGo.AddComponent<SettingsPanel>();
        var settingsSo = new SerializedObject(settings);
        settingsSo.FindProperty("m_TapCatcher").objectReferenceValue = tapButton;
        settingsSo.FindProperty("m_SettingsButton").objectReferenceValue = settingsButton;
        settingsSo.FindProperty("m_Panel").objectReferenceValue = settingsPanelGo;
        settingsSo.FindProperty("m_CopyButton").objectReferenceValue = copyLogButton;
        settingsSo.FindProperty("m_AspectButton").objectReferenceValue = aspectButton;
        settingsSo.FindProperty("m_AspectLabel").objectReferenceValue =
            aspectButton.GetComponentInChildren<UnityEngine.UI.Text>();
        settingsSo.FindProperty("m_AboutButton").objectReferenceValue = aboutButton;
        settingsSo.FindProperty("m_CloseButton").objectReferenceValue = closeButton;
        settingsSo.FindProperty("m_AboutPanel").objectReferenceValue = aboutPanelGo;
        settingsSo.FindProperty("m_AboutText").objectReferenceValue = aboutText;
        settingsSo.FindProperty("m_GitHubButton").objectReferenceValue = gitHubButton;
        settingsSo.FindProperty("m_AboutCloseButton").objectReferenceValue = aboutCloseButton;
        settingsSo.FindProperty("m_EventLog").objectReferenceValue = eventLog;
        settingsSo.FindProperty("m_View").objectReferenceValue = view;
        settingsSo.ApplyModifiedProperties();

        var updater = appGo.AddComponent<UpdateChecker>();
        var updaterSo = new SerializedObject(updater);
        updaterSo.FindProperty("m_Banner").objectReferenceValue = updateButton;
        updaterSo.FindProperty("m_BannerText").objectReferenceValue =
            updateButton.GetComponentInChildren<UnityEngine.UI.Text>();
        updaterSo.ApplyModifiedProperties();

        EditorSceneManager.SaveScene(scene, "Assets/Scenes/Fullscreen.unity");
        AssetDatabase.SaveAssets();
        Debug.Log("[ProjectSetup] Fullscreen scene created");
    }

    /// <summary>THE product build: fullscreen camera-only app.</summary>
    public static void BuildApk()
    {
        Build("Assets/Scenes/Fullscreen.unity", "Builds/XrealEyeViewer.apk");
    }

    /// <summary>Kept for compatibility with older notes; same as BuildApk.</summary>
    public static void BuildFullscreenApk() => BuildApk();

    /// <summary>Diagnostic build: static cube scene (was milestone 1's smoke test).</summary>
    public static void BuildCubeApk()
    {
        Build("Assets/Scenes/Main.unity", "Builds/XrealEyeViewer-cube-diagnostic.apk");
    }

    /// <summary>Milestone 2: build the UNMODIFIED SDK sample scene instead of ours.</summary>
    public static void BuildSampleApk()
    {
        Build("Assets/Samples/XREAL XR Plugin/3.1.0/Camera Features/RGBCameraAndCapture/RGBCameraAndCapture.unity",
              "Builds/XrealEyeViewer-M2-sample.apk");
    }

    static void Build(string scene, string output)
    {
        // The Hub-installed embedded toolchain isn't auto-detected in batchmode on
        // this machine ("JDK not found" despite the module being present), so pin
        // the paths explicitly. These persist in EditorPrefs.
        string playbackEngine = Path.Combine(
            Path.GetDirectoryName(EditorApplication.applicationPath), "Data", "PlaybackEngines", "AndroidPlayer");
        UnityEditor.Android.AndroidExternalToolsSettings.jdkRootPath = Path.Combine(playbackEngine, "OpenJDK");
        UnityEditor.Android.AndroidExternalToolsSettings.sdkRootPath = Path.Combine(playbackEngine, "SDK");
        UnityEditor.Android.AndroidExternalToolsSettings.ndkRootPath = Path.Combine(playbackEngine, "NDK");
        UnityEditor.Android.AndroidExternalToolsSettings.gradlePath = string.Empty; // use embedded gradle
        Debug.Log($"[ProjectSetup] JDK: {UnityEditor.Android.AndroidExternalToolsSettings.jdkRootPath}");

        Directory.CreateDirectory("Builds");
        var report = UnityEditor.BuildPipeline.BuildPlayer(
            new[] { scene }, output, BuildTarget.Android, BuildOptions.None);
        Debug.Log($"[ProjectSetup] Build result: {report.summary.result}, size: {report.summary.totalSize / (1024 * 1024)} MB, errors: {report.summary.totalErrors}");
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            EditorApplication.Exit(1);
    }
}
