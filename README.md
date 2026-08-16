# Eye Viewer

<p align="center">
  <img src="Assets/Icons/icon_legacy.png" width="128" alt="Eye Viewer icon">
</p>

<p align="center">
  <a href="https://github.com/Blise518B/XrealEyeViewer/releases/latest">
    <img src="https://img.shields.io/badge/⬇%20Download%20for%20Android-XrealEyeViewer.apk-2ea44f?style=for-the-badge" alt="Download the latest APK">
  </a>
</p>

Turn your **XREAL Eye** camera into a first-person Discord stream. Eye Viewer puts
the live camera feed fullscreen on your phone's display — share your screen in
Discord and everyone sees what you see.

## What it does

- Live XREAL Eye camera feed, fullscreen on the phone display
- Made for **Discord screen share**: share your screen, stream your eyes
- Aspect modes (Fit / Fill / 16:9 crop / Stretch) — tap the screen → Settings
- Built-in telemetry log with one-tap copy, for when the glasses act up
- Keeps the screen awake while streaming, recovers from unplugs, notifies you
  when a new version is out

Works standalone — **no ControlGlasses app needed**.

## Quick start

1. Hit the big **Download** button above and open the APK on your phone
   (allow "install unknown apps" when Android asks — there's no Play Store listing).
2. Plug your XREAL One / One Pro glasses (with the Eye module) into the phone.
3. Launch **Eye Viewer**. After a few seconds of "Connecting…" the feed appears.
4. Discord → voice channel → **Share Your Screen**. Done.

## Good to know

- **Needs:** XREAL One–series glasses with the Eye camera module, and an Android
  phone with USB-C DisplayPort. Built and tested on a Galaxy S26 Ultra (Android 16).
- **If it won't connect:** kill the app → unplug the glasses → plug them back in →
  launch the app. The app tells you this too when it's stuck.
- **Glasses fell asleep?** They doze when lying around. Pick them up first, then
  tap **Reconnect**.
- The glasses themselves stay transparent — this app deliberately renders nothing
  into them. On Android 16, XREAL's display path is unstable (their known issue),
  so Eye Viewer talks only to the camera and leaves the display alone. DeX on the
  glasses works fine at the same time.
- Tap the screen anytime → **Settings** → aspect ratio, copy log, about.

## From source

Unity 2022.3 LTS (Android modules) + XREAL SDK 3.1.0. The SDK is not in the repo:

1. Download **XREAL SDK for Unity 3.1.0** from [developer.xreal.com](https://developer.xreal.com/download/)
   and save it as `com.xreal.xr.orig.tar.gz` in the project root.
2. `.\sdk-patches\apply-patches.ps1` — builds the patched SDK tarball this project
   uses (see [sdk-patches/README.md](sdk-patches/README.md) for what and why).
3. Build headless:

```
Unity.exe -batchmode -quit -projectPath . -executeMethod ProjectSetup.Apply
Unity.exe -batchmode -quit -projectPath . -executeMethod ProjectSetup.BuildApk
```

APK lands in `Builds/`. Deploy over wireless adb with `.\deploy.ps1` (see the
script header).

Releases: tag `vX.Y.Z` with the APK attached — the in-app update check compares
against the latest release tag.

## License

[MIT](LICENSE) — the XREAL SDK itself is XREAL's and not distributed here.

---

*Built with the help of AI.*
