using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

public partial class MainWindow
{
    private StudioPatch? _compare;
    private ControllerAudio.Clip? _clip;
    private bool _recording, _loadingPatch;
    private long _fftTime;
    private StudioPatch CapturePatch() => new(PatchOn.IsChecked == true,
        (int)PatchLeftHz.Value,
        (int)PatchRightHz.Value,
        (int)PatchLeftGain.Value,
        (int)PatchRightGain.Value,
        (int)PatchAttack.Value,
        (int)PatchDecay.Value,
        (int)PatchSustain.Value,
        (int)PatchRelease.Value,
        (int)PatchBalance.Value,
        (int)PatchTexture.Value,
        (int)PatchBass.Value,
        (int)PatchMid.Value,
        (int)PatchTreble.Value,
        (int)PatchCeiling.Value,
        (int)PatchHold.Value);

    private void LoadPatch(StudioPatch patch)
    {
        _loadingPatch = true;
        var ready = _uiReady;
        _uiReady = false;
        patch = patch.Safe();
        PatchOn.IsChecked = patch.Enabled;
        PatchLeftHz.Value = patch.LeftHz;
        PatchRightHz.Value = patch.RightHz;
        PatchLeftGain.Value = patch.LeftGain;
        PatchRightGain.Value = patch.RightGain;
        PatchAttack.Value = patch.Attack;
        PatchDecay.Value = patch.Decay;
        PatchSustain.Value = patch.Sustain;
        PatchRelease.Value = patch.Release;
        PatchBalance.Value = patch.Balance;
        PatchTexture.Value = patch.Texture;
        PatchBass.Value = patch.Bass;
        PatchMid.Value = patch.Mid;
        PatchTreble.Value = patch.Treble;
        PatchCeiling.Value = patch.Ceiling;
        PatchHold.Value = patch.Hold;
        PatchPreset.SelectedIndex = Array.IndexOf(StudioPatch.Presets, patch);
        if (PatchPreset.SelectedIndex < 0) PatchPreset.SelectedIndex = StudioPatch.Presets.Length;
        Envelope.Patch = patch;
        _uiReady = ready;
        _loadingPatch = false;
    }

    private void Patch_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_uiReady || _loadingPatch) return;
        PatchPreset.SelectedIndex = StudioPatch.Presets.Length;
        Envelope.Patch = CapturePatch();
        PushSettings();
    }

    private void Preset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingPatch || !_uiReady || PatchPreset.SelectedIndex < 0 || PatchPreset.SelectedIndex >= StudioPatch.Presets.Length) return;
        LoadPatch(StudioPatch.Presets[PatchPreset.SelectedIndex]);
        PushSettings();
    }

    private ControllerAudio? ReadyAudio()
    {
        if (!_effectsPaused && !EffectiveNative && MuteRumbleToggle.IsChecked != true
            && HdHapticsToggle.IsChecked == true && _engine?.StudioAudio is { Ready: true } audio) return audio;
        Notice("هپتیک HD را در حالت سازگاری فعال کنید و توقف افکت‌ها را بردارید.");
        return null;
    }
    private void StudioPlay_Click(object sender, RoutedEventArgs e)
    {
        var p = CapturePatch();
        ReadyAudio()?.PreviewPatch(((Button)sender).Tag switch
        {
            "L" => p with { RightGain = 0, Balance = 0 },
            "R" => p with { LeftGain = 0, Balance = 0 },
            _ => p
        });
    }

    private void StoreA_Click(object sender, RoutedEventArgs e)
    {
        _compare = CapturePatch();
        SwapButton.IsEnabled = true;
        Notice("الگوی A ذخیره شد.");
    }
    private void SwapA_Click(object sender, RoutedEventArgs e)
    {
        if (_compare == null) return;
        var p = CapturePatch();
        LoadPatch(_compare);
        _compare = p;
        PushSettings();
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recording) { EndRecording(); return; }
        if (ReadyAudio() is not { } audio) return;
        _recording = true;
        _clip = new();
        audio.Record(_clip);
        RecordButton.Content = Loc.T("توقف ضبط");
        ReplayButton.IsEnabled = false;
    }
    private void EndRecording()
    {
        if (!_recording) return;
        _recording = false;
        _engine?.StudioAudio.Record(null);
        RecordButton.Content = Loc.T("ضبط ۶ ثانیه");
        ReplayButton.IsEnabled = _clip?.Length > 0;
    }
    private void Replay_Click(object sender, RoutedEventArgs e)
    {
        if (_clip is { Length: > 0 } && !_recording) ReadyAudio()?.Replay(_clip);
    }

    private void UpdateStudio(EngineFrame frame)
    {
        if (_engine == null) return;
        var audio = _engine.StudioAudio;
        var watch = Scope.IsVisible && WindowState != WindowState.Minimized && IsVisible;
        audio.Monitor.Watching = watch;
        if (_recording && (_clip!.Length >= _clip.Left.Length || !audio.Ready || !audio.IsRecording)) EndRecording();
        if (!watch || Environment.TickCount64 - _fftTime < 90) return;
        _fftTime = Environment.TickCount64;
        audio.Monitor.Spectrum(Scope.Bins);
        Scope.InvalidateVisual();
        StudioBadge.Text = _recording ? $"REC  {_clip!.Length / 48000d:0.0} / 6 s" :
            frame.Status.Native ? "Native" : audio.Ready ? "HD  /  48 kHz" : "HD  /  —";
    }

    private void ImportPatch_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Haptic Studio (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var patch = StudioPatchFile.Read(dialog.FileName);
            LoadPatch(patch);
            PushSettings();
            Notice("الگو وارد شد.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        { Notice("فایل الگو معتبر یا خواندنی نیست."); }
    }

    private void ExportPatch_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Haptic Studio (*.json)|*.json", FileName = "studio-patch.json", DefaultExt = ".json"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllBytes(dialog.FileName, StudioPatchFile.Encode(CapturePatch()));
            Notice("فایل الگو ذخیره شد.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Notice("ذخیرهٔ فایل الگو ممکن نیست."); }
    }

    private void Tuning_Click(object sender, RoutedEventArgs e)
    {
        if (_engine?.Frame.Status.TuningKey is not { Length: > 0 } id) { Notice("شناسهٔ پایدار در دسترس نیست."); return; }
        var path = Path.Combine(Path.GetDirectoryName(GameLibrary.DefaultPath)!, $"tuning-{id}.json");
        try
        {
            if (((Button)sender).Tag as string == "save")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(CapturePatch()));
                File.Move(path + ".tmp", path, true);
                Notice("تنظیم ثبت شد.");
            }
            else if (File.Exists(path) && JsonSerializer.Deserialize<StudioPatch>(File.ReadAllText(path)) is { } p)
            { LoadPatch(p); PushSettings(); }
            else Notice("تنظیمی ثبت نشده است.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { Notice(ex.Message); }
    }
}
