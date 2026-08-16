using System.Collections;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Checks GitHub releases once per launch. If a newer version exists, shows a
/// small banner; tapping it opens the release page (and stops nagging about
/// that version). Fails silently offline — the app never depends on it.
/// </summary>
public class UpdateChecker : MonoBehaviour
{
    [SerializeField] Button m_Banner;
    [SerializeField] Text m_BannerText;

    const string DismissedKey = "DismissedUpdateTag";
    string m_LatestTag;

    void Start()
    {
        m_Banner.gameObject.SetActive(false);
        m_Banner.onClick.AddListener(OpenReleasePage);
        StartCoroutine(Check());
    }

    IEnumerator Check()
    {
        yield return new WaitForSecondsRealtime(8f); // let the session init have the spotlight
        using var req = UnityWebRequest.Get(AppInfo.LatestReleaseApi);
        req.SetRequestHeader("User-Agent", AppInfo.Repo); // GitHub API requires one
        req.timeout = 15;
        yield return req.SendWebRequest();
        if (req.result != UnityWebRequest.Result.Success)
        {
            EventLog.Log($"Update check skipped ({req.result})");
            yield break;
        }

        var match = Regex.Match(req.downloadHandler.text, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
        if (!match.Success)
            yield break;
        m_LatestTag = match.Groups[1].Value;

        if (!IsNewer(m_LatestTag, Application.version) || PlayerPrefs.GetString(DismissedKey) == m_LatestTag)
            yield break;

        EventLog.Log($"Update available: {m_LatestTag} (installed {Application.version})");
        m_BannerText.text = $"Update {m_LatestTag} available — tap to download";
        m_Banner.gameObject.SetActive(true);
    }

    void OpenReleasePage()
    {
        PlayerPrefs.SetString(DismissedKey, m_LatestTag);
        m_Banner.gameObject.SetActive(false);
        Application.OpenURL(AppInfo.LatestReleaseUrl);
    }

    static bool IsNewer(string tag, string current)
    {
        tag = tag.TrimStart('v', 'V');
        return System.Version.TryParse(tag, out var t)
            && System.Version.TryParse(current, out var c)
            && t > c;
    }
}
