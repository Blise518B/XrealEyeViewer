# SDK patches (`XREAL_NO_DISPLAY`)

The XREAL SDK 3.1.0 tarball is **not** included in this repo (XREAL's license, plus
it's ~250 MB). This folder recreates the exact SDK state the project builds against.

`xreal-no-display.patch` modifies three SDK files, all gated behind the
`XREAL_NO_DISPLAY` scripting define (set automatically by `ProjectSetup.Apply`):

| File | Change |
|---|---|
| `XREALXRLoader.cs` | Never create/start the XR **display subsystem** — its swapchain code SIGSEGVs on Android 16 (S26 Ultra), and this camera-only app never renders to the glasses. |
| `XREALCallbackHandler.cs` | Don't `Application.Quit()` on glasses unplug / session force-quit — the app shows its own status and recovers instead. |
| `XREALNativeErrorNotification.cs` | No SDK error popups (each of their close actions quits the app). |

Without the define, the patched SDK behaves exactly like the pristine one.

**Usage:** see `apply-patches.ps1` (download SDK → save as `com.xreal.xr.orig.tar.gz`
in the project root → run the script).
