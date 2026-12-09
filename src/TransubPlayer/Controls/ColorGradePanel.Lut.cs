using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TransubPlayer.Localization;
using TransubPlayer.Services;

namespace TransubPlayer.Controls;

public partial class ColorGradePanel
{
    private bool _suppressLut;

    private void ReloadLutUi()
    {
        if (!_bound || LutBox is null || LutAutoSidecarBox is null || _settings is null)
            return;

        _suppressLut = true;
        try
        {
            LutAutoSidecarBox.IsChecked = _settings.LutAutoSidecar;
            if (LutStrengthSlider is not null)
            {
                LutStrengthSlider.Value = _settings.GetLutStrength();
                if (LutStrengthValue is not null)
                    LutStrengthValue.Text = ((int)Math.Round(LutStrengthSlider.Value)).ToString();
                if (LutStrengthReset is not null)
                    LutStrengthReset.IsEnabled = Math.Abs(LutStrengthSlider.Value - 100) >= 0.5;
            }

            LutBox.Items.Clear();

            var (active, fromSidecar) = _getLutState?.Invoke() ?? (null, false);
            LutPresets.EnsureInstalled();
            var selectedIndex = 0;

            LutBox.Items.Add(new ComboBoxItem
            {
                Content = Loc.Get("Main.Menu.LutOff"),
                Tag = "",
            });
            if (string.IsNullOrWhiteSpace(active))
                selectedIndex = 0;

            if (fromSidecar && !string.IsNullOrWhiteSpace(active))
            {
                selectedIndex = LutBox.Items.Count;
                LutBox.Items.Add(new ComboBoxItem
                {
                    Content = Loc.Format("Main.Menu.LutSidecarCurrent", Path.GetFileName(active)),
                    Tag = active,
                    IsEnabled = false,
                });
            }

            foreach (var (preset, path) in LutPresets.ListInstalled())
            {
                if (!fromSidecar && PathsEqual(active, path))
                    selectedIndex = LutBox.Items.Count;
                LutBox.Items.Add(new ComboBoxItem
                {
                    Content = Loc.Get(preset.LabelKey),
                    Tag = path,
                });
            }

            if (!string.IsNullOrWhiteSpace(_settings.LutPath)
                && File.Exists(_settings.LutPath)
                && LutPresets.IdForPath(_settings.LutPath) is null
                && !(fromSidecar && PathsEqual(active, _settings.LutPath)))
            {
                if (!fromSidecar && PathsEqual(active, _settings.LutPath))
                    selectedIndex = LutBox.Items.Count;
                LutBox.Items.Add(new ComboBoxItem
                {
                    Content = Path.GetFileName(_settings.LutPath),
                    Tag = _settings.LutPath,
                    ToolTip = _settings.LutPath,
                });
            }

            if (LutBox.Items.Count > 0)
                LutBox.SelectedIndex = Math.Clamp(selectedIndex, 0, LutBox.Items.Count - 1);
        }
        finally
        {
            _suppressLut = false;
        }
    }

    private void LutBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressLut || !_bound || _applyLut is null) return;
        if (LutBox.SelectedItem is not ComboBoxItem { IsEnabled: true, Tag: string path })
            return;

        try
        {
            NoteManualGradeEdit();
            _applyLut(string.IsNullOrWhiteSpace(path) ? null : path);
            LutChanged?.Invoke();
            ReloadLutUi();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                UserFacingErrors.Message(ex),
                Loc.Get("ColorGrade.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void LutAutoSidecar_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressLut || !_bound || _setLutAutoSidecar is null || LutAutoSidecarBox is null)
            return;
        _setLutAutoSidecar(LutAutoSidecarBox.IsChecked == true);
        LutChanged?.Invoke();
        ReloadLutUi();
    }

    private void LutStrength_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressLut || !_bound || _settings is null || LutStrengthSlider is null)
            return;
        var strength = (int)Math.Round(LutStrengthSlider.Value);
        if (LutStrengthValue is not null)
            LutStrengthValue.Text = strength.ToString();
        if (LutStrengthReset is not null)
            LutStrengthReset.IsEnabled = strength != 100;
        if (_settings.GetLutStrength() == strength)
            return;
        NoteManualGradeEdit();
        // Debounce like grade sliders — each tick rebuilds vf + may rewrite a diluted .cube.
        _lutStrengthPending = true;
        _lutStrengthTimer.Stop();
        _lutStrengthTimer.Start();
    }

    private void LutStrengthTimer_Tick(object? sender, EventArgs e)
    {
        _lutStrengthTimer.Stop();
        FlushLutStrength();
    }

    private void FlushLutStrength()
    {
        if (!_lutStrengthPending || _settings is null || LutStrengthSlider is null)
            return;
        _lutStrengthPending = false;
        var strength = (int)Math.Round(LutStrengthSlider.Value);
        if (_settings.GetLutStrength() == strength)
            return;
        _setLutStrength?.Invoke(strength);
    }

    private void LutBrowse_Click(object sender, RoutedEventArgs e)
    {
        if (_applyLut is null) return;
        var dlg = new OpenFileDialog
        {
            Title = Loc.Get("Main.Menu.LutBrowse"),
            Filter = Loc.Get("Main.Menu.LutFilter"),
            CheckFileExists = true,
            Multiselect = false,
        };
        try
        {
            var initial = AppPaths.LutsDir;
            if (Directory.Exists(initial))
                dlg.InitialDirectory = initial;
        }
        catch
        {
            // ignore
        }

        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            NoteManualGradeEdit();
            _applyLut(dlg.FileName);
            LutChanged?.Invoke();
            ReloadLutUi();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                UserFacingErrors.Message(ex),
                Loc.Get("ColorGrade.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void LutOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            LutPresets.EnsureInstalled();
            var dir = AppPaths.LutsDir;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                Window.GetWindow(this),
                Loc.Format("Errors.OpenFolder", ex.Message),
                Loc.Get("ColorGrade.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private static bool PathsEqual(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        try
        {
            return string.Equals(
                Path.GetFullPath(a),
                Path.GetFullPath(b),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
