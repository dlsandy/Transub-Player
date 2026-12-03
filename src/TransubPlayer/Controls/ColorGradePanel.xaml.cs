using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TransubPlayer.Localization;
using TransubPlayer.Services;

namespace TransubPlayer.Controls;

public partial class ColorGradePanel : UserControl
{
    private AppSettings? _settings;
    private Action<ColorGradeParams>? _apply;
    private Action? _reset;
    private Action<string?>? _applyLut;
    private Func<(string? Path, bool FromSidecar)>? _getLutState;
    private Action<bool>? _setLutAutoSidecar;
    private readonly DispatcherTimer _applyTimer;
    private bool _suppress;
    private bool _suppressPreset;
    private bool _applyPending;
    private ColorGradeParams? _lastSent;
    private bool _bound;

    public ColorGradePanel()
    {
        _applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _applyTimer.Tick += ApplyTimer_Tick;
        InitializeComponent();
        RefreshResetButtons();
        Unloaded += (_, _) =>
        {
            _applyTimer.Stop();
            FlushApply();
        };
    }

    /// <summary>Fired after a named preset is written so the owner can refresh the 调色 menu.</summary>
    public event Action? Saved;

    /// <summary>Fired when LUT selection changes from the panel.</summary>
    public event Action? LutChanged;

    public void Bind(
        AppSettings settings,
        Action<ColorGradeParams> apply,
        Action reset,
        Action<string?>? applyLut = null,
        Func<(string? Path, bool FromSidecar)>? getLutState = null,
        Action<bool>? setLutAutoSidecar = null)
    {
        _settings = settings;
        _apply = apply;
        _reset = reset;
        _applyLut = applyLut;
        _getLutState = getLutState;
        _setLutAutoSidecar = setLutAutoSidecar;
        _bound = true;
        LoadFromSettings();
        ReloadLutUi();
    }

    public void ReloadFromSettings()
    {
        LoadFromSettings();
        ReloadLutUi();
    }

    public void FlushPending()
    {
        _applyTimer.Stop();
        FlushApply();
    }

    private void LoadFromSettings()
    {
        if (!_bound || _settings is null) return;
        _suppress = true;
        try
        {
            var p = _settings.GetColorGrade();
            BrightnessSlider.Value = p.Brightness;
            ContrastSlider.Value = p.Contrast;
            SaturationSlider.Value = p.Saturation;
            GammaSlider.Value = p.Gamma;
            TemperatureSlider.Value = p.Temperature;
            HueSlider.Value = p.Hue;
            ShadowsSlider.Value = p.Shadows;
            HighlightsSlider.Value = p.Highlights;
            SharpnessSlider.Value = p.Sharpness;
            RefreshValueLabels();
            RefreshSavedPresets(selectMatching: true);
            _lastSent = p.Clone();
            _applyPending = false;
            _applyTimer.Stop();
        }
        finally
        {
            _suppress = false;
        }
    }

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppress || !IsLoaded || !_bound) return;
        RefreshValueLabels();
        SyncSavedPresetSelectionToSliders();
        _applyPending = true;
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void ApplyTimer_Tick(object? sender, EventArgs e)
    {
        _applyTimer.Stop();
        FlushApply();
    }

    private void FlushApply()
    {
        if (!_applyPending || _apply is null) return;
        _applyPending = false;
        var p = ReadSliders();
        if (_lastSent is not null && _lastSent.EqualsValues(p))
            return;
        _lastSent = p.Clone();
        _apply(p);
    }

    private void RefreshValueLabels()
    {
        BrightnessValue.Text = Format(BrightnessSlider.Value);
        ContrastValue.Text = Format(ContrastSlider.Value);
        SaturationValue.Text = Format(SaturationSlider.Value);
        GammaValue.Text = Format(GammaSlider.Value);
        TemperatureValue.Text = Format(TemperatureSlider.Value);
        HueValue.Text = Format(HueSlider.Value);
        ShadowsValue.Text = Format(ShadowsSlider.Value);
        HighlightsValue.Text = Format(HighlightsSlider.Value);
        SharpnessValue.Text = Format(SharpnessSlider.Value);
        RefreshResetButtons();
    }

    private void RefreshResetButtons()
    {
        BrightnessReset.IsEnabled = ColorGradeParams.FromSlider(BrightnessSlider.Value) != 0;
        ContrastReset.IsEnabled = ColorGradeParams.FromSlider(ContrastSlider.Value) != 0;
        SaturationReset.IsEnabled = ColorGradeParams.FromSlider(SaturationSlider.Value) != 0;
        GammaReset.IsEnabled = ColorGradeParams.FromSlider(GammaSlider.Value) != 0;
        TemperatureReset.IsEnabled = ColorGradeParams.FromSlider(TemperatureSlider.Value) != 0;
        HueReset.IsEnabled = ColorGradeParams.FromSlider(HueSlider.Value) != 0;
        ShadowsReset.IsEnabled = ColorGradeParams.FromSlider(ShadowsSlider.Value) != 0;
        HighlightsReset.IsEnabled = ColorGradeParams.FromSlider(HighlightsSlider.Value) != 0;
        SharpnessReset.IsEnabled = ColorGradeParams.FromSlider(SharpnessSlider.Value) != 0;
    }

    private void ResetItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;
        var slider = ResolveSlider(tag);
        if (slider is null) return;
        if (ColorGradeParams.FromSlider(slider.Value) == 0) return;
        slider.Value = 0;
    }

    private Slider? ResolveSlider(string tag) => tag switch
    {
        "Brightness" => BrightnessSlider,
        "Contrast" => ContrastSlider,
        "Saturation" => SaturationSlider,
        "Gamma" => GammaSlider,
        "Temperature" => TemperatureSlider,
        "Hue" => HueSlider,
        "Shadows" => ShadowsSlider,
        "Highlights" => HighlightsSlider,
        "Sharpness" => SharpnessSlider,
        _ => null,
    };

    private ColorGradeParams ReadSliders() => new()
    {
        Brightness = ColorGradeParams.FromSlider(BrightnessSlider.Value),
        Contrast = ColorGradeParams.FromSlider(ContrastSlider.Value),
        Saturation = ColorGradeParams.FromSlider(SaturationSlider.Value),
        Gamma = ColorGradeParams.FromSlider(GammaSlider.Value),
        Temperature = ColorGradeParams.FromSlider(TemperatureSlider.Value),
        Hue = ColorGradeParams.FromSlider(HueSlider.Value),
        Shadows = ColorGradeParams.FromSlider(ShadowsSlider.Value),
        Highlights = ColorGradeParams.FromSlider(HighlightsSlider.Value),
        Sharpness = ColorGradeParams.FromSlider(SharpnessSlider.Value),
    };

    private void ApplyParamsToSliders(ColorGradeParams p)
    {
        _suppress = true;
        try
        {
            BrightnessSlider.Value = p.Brightness;
            ContrastSlider.Value = p.Contrast;
            SaturationSlider.Value = p.Saturation;
            GammaSlider.Value = p.Gamma;
            TemperatureSlider.Value = p.Temperature;
            HueSlider.Value = p.Hue;
            ShadowsSlider.Value = p.Shadows;
            HighlightsSlider.Value = p.Highlights;
            SharpnessSlider.Value = p.Sharpness;
            RefreshValueLabels();
        }
        finally
        {
            _suppress = false;
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _applyTimer.Stop();
        _applyPending = false;
        _reset?.Invoke();
        LoadFromSettings();
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var name = (PresetNameBox.Text ?? "").Trim();
        var owner = Window.GetWindow(this);
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(
                owner,
                Loc.Get("ColorGrade.SavePreset.NeedName"),
                Loc.Get("ColorGrade.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            PresetNameBox.Focus();
            return;
        }

        if (_apply is null) return;

        try
        {
            FlushApply();
            var parameters = ReadSliders();
            _lastSent = parameters.Clone();
            _apply(parameters);
            ColorGradeStore.Save(name, parameters);
            PresetNameBox.Text = "";
            RefreshSavedPresets(selectMatching: true);
            MessageBox.Show(
                owner,
                Loc.Format("ColorGrade.SavePreset.Done", name),
                Loc.Get("ColorGrade.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Saved?.Invoke();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                owner,
                Loc.Format("ColorGrade.SavePreset.Failed", ex.Message),
                Loc.Get("ColorGrade.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void RefreshSavedPresets(bool selectMatching)
    {
        if (SavedPresetBox is null || SavedPresetRow is null) return;

        var saved = ColorGradeStore.List();
        SavedPresetRow.Visibility = saved.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (saved.Count == 0)
        {
            _suppressPreset = true;
            try
            {
                SavedPresetBox.Items.Clear();
            }
            finally
            {
                _suppressPreset = false;
            }
            return;
        }

        var current = ReadSliders();
        _suppressPreset = true;
        try
        {
            SavedPresetBox.Items.Clear();
            SavedPresetBox.Items.Add(new ComboBoxItem
            {
                Content = Loc.Get("ColorGrade.SavedPresets.Manual"),
                Tag = null,
            });

            var matchIndex = 0;
            for (var i = 0; i < saved.Count; i++)
            {
                var (name, path, parameters) = saved[i];
                SavedPresetBox.Items.Add(new ComboBoxItem
                {
                    Content = name,
                    Tag = parameters,
                    ToolTip = path,
                });
                if (selectMatching && current.EqualsValues(parameters))
                    matchIndex = i + 1;
            }

            SavedPresetBox.SelectedIndex = matchIndex;
        }
        finally
        {
            _suppressPreset = false;
        }
    }

    private void SyncSavedPresetSelectionToSliders()
    {
        if (SavedPresetRow.Visibility != Visibility.Visible) return;
        var current = ReadSliders();
        _suppressPreset = true;
        try
        {
            var match = 0;
            for (var i = 1; i < SavedPresetBox.Items.Count; i++)
            {
                if (SavedPresetBox.Items[i] is ComboBoxItem { Tag: ColorGradeParams p }
                    && current.EqualsValues(p))
                {
                    match = i;
                    break;
                }
            }

            if (SavedPresetBox.SelectedIndex != match)
                SavedPresetBox.SelectedIndex = match;
        }
        finally
        {
            _suppressPreset = false;
        }
    }

    private void SavedPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPreset || !_bound || _apply is null) return;
        if (SavedPresetBox.SelectedItem is not ComboBoxItem { Tag: ColorGradeParams parameters })
            return;

        _applyTimer.Stop();
        _applyPending = false;
        ApplyParamsToSliders(parameters);
        _lastSent = parameters.Clone();
        _apply(parameters);
    }

    private static string Format(double v)
    {
        var n = ColorGradeParams.FromSlider(v);
        return n > 0 ? $"+{n}" : n.ToString();
    }
}
