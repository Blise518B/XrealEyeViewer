using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Out-of-the-way settings: invisible by default, a screen tap reveals a small
/// Settings button for a few seconds; the panel offers Copy-log and aspect-ratio
/// switching at any time (also while the feed is streaming).
/// </summary>
public class SettingsPanel : MonoBehaviour
{
    [SerializeField] Button m_TapCatcher;     // transparent, fullscreen, under all real UI
    [SerializeField] Button m_SettingsButton; // small corner button, auto-hides
    [SerializeField] GameObject m_Panel;
    [SerializeField] Button m_CopyButton;
    [SerializeField] Button m_AspectButton;
    [SerializeField] Text m_AspectLabel;
    [SerializeField] Button m_AboutButton;
    [SerializeField] Button m_CloseButton;
    [SerializeField] GameObject m_AboutPanel;
    [SerializeField] Text m_AboutText;
    [SerializeField] Button m_GitHubButton;
    [SerializeField] Button m_AboutCloseButton;
    [SerializeField] EventLog m_EventLog;
    [SerializeField] EyeCameraView m_View;

    const float RevealSeconds = 5f;
    float m_HideAt;

    void Start()
    {
        m_TapCatcher.onClick.AddListener(OnScreenTap);
        m_SettingsButton.onClick.AddListener(OnSettings);
        m_CopyButton.onClick.AddListener(() => m_EventLog.CopyToClipboard());
        m_AspectButton.onClick.AddListener(OnCycleAspect);
        m_CloseButton.onClick.AddListener(OnClose);
        m_AboutButton.onClick.AddListener(() => { m_Panel.SetActive(false); m_AboutPanel.SetActive(true); });
        m_GitHubButton.onClick.AddListener(() => Application.OpenURL(AppInfo.RepoUrl));
        m_AboutCloseButton.onClick.AddListener(() => m_AboutPanel.SetActive(false));
        if (m_AboutText != null)
            m_AboutText.text = $"Eye Viewer v{Application.version}\n\nXREAL Eye camera feed on the phone screen,\nbuilt for Discord first-person streaming.\n\nMade by {AppInfo.Author}";
        m_SettingsButton.gameObject.SetActive(false);
        m_Panel.SetActive(false);
        m_AboutPanel.SetActive(false);
        UpdateAspectLabel();
    }

    void Update()
    {
        if (m_SettingsButton.gameObject.activeSelf && !m_Panel.activeSelf && Time.unscaledTime > m_HideAt)
            m_SettingsButton.gameObject.SetActive(false);
    }

    void OnScreenTap()
    {
        m_SettingsButton.gameObject.SetActive(true);
        m_HideAt = Time.unscaledTime + RevealSeconds;
    }

    void OnSettings()
    {
        m_Panel.SetActive(true);
    }

    void OnCycleAspect()
    {
        m_View.SetAspectMode((m_View.GetAspectMode() + 1) % EyeCameraView.AspectModeNames.Length);
        UpdateAspectLabel();
        EventLog.Log($"Aspect mode: {EyeCameraView.AspectModeNames[m_View.GetAspectMode()]}");
    }

    void OnClose()
    {
        m_Panel.SetActive(false);
        m_SettingsButton.gameObject.SetActive(false);
    }

    void UpdateAspectLabel()
    {
        if (m_AspectLabel != null)
            m_AspectLabel.text = $"Aspect: {EyeCameraView.AspectModeNames[m_View.GetAspectMode()]}";
    }
}
