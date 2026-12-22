using System;
using System.IO;
using System.Windows;

namespace ActionsSetup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] == "--check-extract")
        {
            try
            {
                InstallerEngine.ExtractPayloadTo(Path.GetFullPath(e.Args[1]), VoiceModelChoice.Base);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
            }
            return;
        }
        if (e.Args.Length == 2 && e.Args[0] == "--check-extract-novoice")
        {
            try
            {
                InstallerEngine.ExtractPayloadTo(Path.GetFullPath(e.Args[1]), VoiceModelChoice.None);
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
