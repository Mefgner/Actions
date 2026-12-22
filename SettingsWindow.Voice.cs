using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Actions;

/// <summary>The voice card in the settings dialog. Left out of the default build.</summary>
public partial class SettingsWindow
{
    LocalWhisper? whisper;
    CancellationTokenSource? micTestCts;

    internal void ShowVoice(LocalWhisper engine)
    {
        whisper = engine;
        if (!whisper.IsAvailable) return;
        VoiceCard.Visibility = Visibility.Visible;
        AutoListenBox.IsChecked = UserSettings.LoadAutoListen();

        MicBox.Items.Clear();
        int savedMic = UserSettings.LoadMicDeviceIndex();
        var defItem = new ComboBoxItem { Content = "System default microphone", Tag = -1 };
        MicBox.Items.Add(defItem);
        if (savedMic == -1) MicBox.SelectedItem = defItem;
        var devices = VoiceCapture.ListInputDevices();
        for (int i = 0; i < devices.Length; i++)
        {
            var item = new ComboBoxItem { Content = devices[i], Tag = i };
            MicBox.Items.Add(item);
            if (savedMic == i) MicBox.SelectedItem = item;
        }
        if (MicBox.SelectedItem == null) MicBox.SelectedItem = defItem;

        VoiceModelBox.Items.Clear();
        foreach (var m in whisper.AvailableModels)
        {
            var item = new ComboBoxItem { Content = m.Label, Tag = m.Id };
            VoiceModelBox.Items.Add(item);
            if (whisper.ActiveModel?.Id.Equals(m.Id, StringComparison.OrdinalIgnoreCase) == true)
                VoiceModelBox.SelectedItem = item;
        }
        VoiceModelBox.IsEnabled = whisper.AvailableModels.Count > 1;

        // Attached after the values are set, so that filling the card saves nothing.
        AutoListenBox.Checked += AutoListenChanged;
        AutoListenBox.Unchecked += AutoListenChanged;
        MicBox.SelectionChanged += MicChanged;
        TestMicBtn.Click += TestMicClick;
        VoiceModelBox.SelectionChanged += VoiceModelChanged;
        Closed += (_, _) => StopMicTest();
    }

    void AutoListenChanged(object sender, RoutedEventArgs e)
    {
        UserSettings.SaveAutoListen(AutoListenBox.IsChecked == true);
        refreshTray();
    }

    void MicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MicBox.SelectedItem is ComboBoxItem { Tag: int id })
        {
            UserSettings.SaveMicDeviceIndex(id);
            if (micTestCts != null)
            {
                StopMicTest();
                StartMicTest();
            }
        }
    }

    void TestMicClick(object sender, RoutedEventArgs e)
    {
        if (micTestCts != null) StopMicTest();
        else StartMicTest();
    }

    void StartMicTest()
    {
        StopMicTest();
        int deviceId = MicBox.SelectedItem is ComboBoxItem { Tag: int id } ? id : -1;
        var cts = new CancellationTokenSource();
        micTestCts = cts;
        TestMicBtn.Content = "Stop Test";
        _ = VoiceCapture.MonitorLevelAsync(deviceId, level =>
            Dispatcher.BeginInvoke(() =>
            {
                if (micTestCts == cts)
                    MicMeterFill.Width = Math.Max(4, MicMeterHost.ActualWidth * level);
            }), cts.Token);
    }

    void StopMicTest()
    {
        if (micTestCts != null)
        {
            micTestCts.Cancel();
            micTestCts.Dispose();
            micTestCts = null;
        }
        TestMicBtn.Content = "Test Mic";
        MicMeterFill.Width = 0;
    }

    void VoiceModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (whisper == null) return;
        if (VoiceModelBox.SelectedItem is ComboBoxItem { Tag: string id })
        {
            whisper.SetModel(id);
            refreshTray();
        }
    }
}
