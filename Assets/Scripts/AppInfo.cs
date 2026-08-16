/// <summary>Single place for identity/links used by About and the update check.</summary>
public static class AppInfo
{
    public const string Author = "Blise518B";
    public const string Repo = "XrealEyeViewer";

    public static string RepoUrl => $"https://github.com/{Author}/{Repo}";
    public static string LatestReleaseUrl => $"{RepoUrl}/releases/latest";
    public static string LatestReleaseApi => $"https://api.github.com/repos/{Author}/{Repo}/releases/latest";
}
