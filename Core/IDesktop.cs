namespace Actions;

/// <summary>Everything an action can do outside Core. The app implements it with Windows APIs.</summary>
internal interface IDesktop
{
    void OpenDownloads();
    void OpenSystemApp(string exeName);
    void OpenShellTarget(string target);
    void OpenDefaultBrowser();
    void OpenAppSettings();
    void CopyToClipboard(string text);
    void CopyFile(string path);
    void RevealFile(string path);
    void CleanClipboard();
    void LockScreen();
    void ToggleWindowsTheme();
    void SetVolume(int percent);
    void SetMute(bool mute);
}
