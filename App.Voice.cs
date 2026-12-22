using System;
using Forms = System.Windows.Forms;

namespace Actions;

/// <summary>Connects offline voice input to the palette, tray and settings. Left out of the default build.</summary>
public partial class App
{
    LocalWhisper? whisper;

    partial void StartVoice(Palette target)
    {
        whisper = new LocalWhisper();
        target.Record = VoiceCapture.RecordUtteranceAsync;
        target.Transcribe = whisper.TranscribeAsync;
        target.WarmUpVoice = whisper.WarmUp;
        target.IsAutoListenEnabled = UserSettings.LoadAutoListen;
        target.VoiceAvailable = whisper.IsAvailable;
    }

    partial void AddVoiceToTray(Forms.ContextMenuStrip menu)
    {
        if (whisper is not { IsAvailable: true }) return;
        var autoListenItem = new Forms.ToolStripMenuItem(Localization.Ui.TrayAutoListen)
        {
            Checked = UserSettings.LoadAutoListen()
        };
        autoListenItem.Click += (_, _) =>
        {
            bool next = !UserSettings.LoadAutoListen();
            UserSettings.SaveAutoListen(next);
            autoListenItem.Checked = next;
        };
        menu.Items.Add(autoListenItem);

        if (whisper.AvailableModels.Count > 1)
        {
            var voiceMenu = new Forms.ToolStripMenuItem(Localization.Ui.TrayVoiceModel);
            foreach (var vm in whisper.AvailableModels)
            {
                var vmItem = new Forms.ToolStripMenuItem(vm.Label)
                {
                    Checked = whisper.ActiveModel?.Id.Equals(vm.Id, StringComparison.OrdinalIgnoreCase) == true
                };
                var modelId = vm.Id;
                vmItem.Click += (_, _) =>
                {
                    whisper.SetModel(modelId);
                    RebuildTray();
                };
                voiceMenu.DropDownItems.Add(vmItem);
            }
            menu.Items.Add(voiceMenu);
        }
    }

    partial void ShowVoiceSettings(SettingsWindow window) => window.ShowVoice(whisper!);

    partial void DiagnoseVoice(string directory, ref int result) => result = VoiceDiagnostics.Run(directory);

    partial void StopVoice() => whisper?.Dispose();
}
