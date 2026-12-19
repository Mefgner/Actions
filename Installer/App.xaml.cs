using System;
using System.IO;
using System.Windows;

namespace ActionsSetup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--check-extract", var targetDir])
        {
            try
            {
                InstallerEngine.ExtractPayloadTo(Path.GetFullPath(targetDir), VoiceModelChoice.Base);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
            }
            return;
        }
        if (e.Args is ["--check-extract-novoice", var noVoiceDir])
        {
            try
            {
                InstallerEngine.ExtractPayloadTo(Path.GetFullPath(noVoiceDir), VoiceModelChoice.None);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
            }
            return;
        }

        var window = new SetupWindow();
        MainWindow = window;
        window.Show();
    }
}
