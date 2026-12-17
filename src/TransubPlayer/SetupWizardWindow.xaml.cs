using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using TransubPlayer.Localization;
using TransubPlayer.Services;

namespace TransubPlayer;

public partial class SetupWizardWindow : Window
{
    private sealed record LabeledOption(string Label, string Value)
    {
        public override string ToString() => Label;
    }

    private readonly AppSettings _settings;
    private SetupDetectResult _detect;
    private int _step;
    private bool _busy;
    private bool _allowClose;
    private bool _assocChoiceInitialized;
    private bool _uiLangBoxSync;
    private string _uiLangSyncAnchor = UiLanguages.Auto;
    private CancellationTokenSource? _workCts;

    public SetupWizardWindow(AppSettings settings)
    {
        _settings = settings;
        if (string.IsNullOrWhiteSpace(_settings.UiLanguage))
            _settings.UiLanguage = UiLanguages.Auto;
        _settings.HfEndpoint = HfEndpoints.NormalizeOrDefault(_settings.HfEndpoint);
        _detect = SetupWizard.Detect(settings);
        InitializeComponent();
        WindowChrome.SetWindowChrome(this, WindowChromeUtil.Create(40, canResize: true));
        Closing += SetupWizardWindow_Closing;
        // First paint of wizard follows OS when preference is auto.
        Loc.Apply(_settings.UiLanguage);
        PopulateCombos();
        LoadPreferencesFromSettings();
        RefreshPreferenceGates();
        ShowStep(0);
    }

    public static bool Show(Window owner, AppSettings settings)
    {
        var win = new SetupWizardWindow(settings) { Owner = owner };
        return win.ShowDialog() == true;
    }

    private void PopulateCombos()
    {
        var uiLang = UiLanguageBox.SelectedValue as string
                     ?? (string.IsNullOrWhiteSpace(_settings.UiLanguage) ? UiLanguages.Auto : _settings.UiLanguage.Trim());
        var translateTarget = TranslateTargetBox.SelectedValue as string
                              ?? TranslateTargets.Normalize(_settings.TranslateTarget);

        _uiLangBoxSync = true;
        try
        {
            UiLanguageBox.ItemsSource = BuildUiLanguageOptions();
            UiLanguageBox.DisplayMemberPath = nameof(LabeledOption.Label);
            UiLanguageBox.SelectedValuePath = nameof(LabeledOption.Value);
            SelectComboValue(UiLanguageBox, uiLang, UiLanguages.Auto);
        }
        finally
        {
            _uiLangBoxSync = false;
        }

        TranslateTargetBox.ItemsSource = new[]
        {
            new LabeledOption(Loc.Get("Settings.TranslateTarget.Zh"), TranslateTargets.Zh),
            new LabeledOption(Loc.Get("Settings.TranslateTarget.ZhHant"), TranslateTargets.ZhHant),
            new LabeledOption(Loc.Get("Settings.TranslateTarget.En"), TranslateTargets.En),
            new LabeledOption(Loc.Get("Settings.TranslateTarget.Es"), TranslateTargets.Es),
            new LabeledOption(Loc.Get("Settings.TranslateTarget.PtBr"), TranslateTargets.PtBr),
            new LabeledOption(Loc.Get("Settings.TranslateTarget.Ja"), TranslateTargets.Ja),
            new LabeledOption(Loc.Get("Settings.TranslateTarget.Ko"), TranslateTargets.Ko),
            new LabeledOption(Loc.Get("Settings.TranslateTarget.Ru"), TranslateTargets.Ru),
        };
        TranslateTargetBox.DisplayMemberPath = nameof(LabeledOption.Label);
        TranslateTargetBox.SelectedValuePath = nameof(LabeledOption.Value);
        SelectComboValue(
            TranslateTargetBox,
            TranslateTargets.Normalize(translateTarget),
            TranslateTargets.FromUiLanguage(uiLang));
    }

    private static LabeledOption[] BuildUiLanguageOptions()
    {
        var list = new List<LabeledOption>
        {
            new(Loc.Get("Common.AutoFollowSystem"), UiLanguages.Auto),
        };
        foreach (var lang in UiLanguages.Catalog)
            list.Add(new LabeledOption(lang.NativeName, lang.Tag));
        return list.ToArray();
    }

    private void LoadPreferencesFromSettings()
    {
        var uiLang = string.IsNullOrWhiteSpace(_settings.UiLanguage) ? UiLanguages.Auto : _settings.UiLanguage.Trim();
        if (!UiLanguages.IsKnownTag(uiLang))
            uiLang = UiLanguages.Auto;
        _uiLangBoxSync = true;
        try
        {
            SelectComboValue(UiLanguageBox, uiLang, UiLanguages.Auto);
        }
        finally
        {
            _uiLangBoxSync = false;
        }
        _uiLangSyncAnchor = uiLang;

        TranslateBox.IsChecked = _settings.TranslateEnabled;
        SelectComboValue(
            TranslateTargetBox,
            TranslateTargets.Normalize(_settings.TranslateTarget),
            TranslateTargets.FromUiLanguage(_settings.UiLanguage));
    }

    private void ApplyPreferencesToSettings()
    {
        _settings.UiLanguage = UiLanguageBox.SelectedValue as string ?? UiLanguages.Auto;
        _settings.TranslateEnabled = TranslateBox.IsChecked == true;
        _settings.TranslateTarget = TranslateTargetBox.SelectedValue as string
            ?? TranslateTargets.FromUiLanguage(_settings.UiLanguage);
        _settings.HfEndpoint = HfEndpoints.NormalizeOrDefault(_settings.HfEndpoint);
        PresetReadiness.InvalidateDiskProbe();
        _settings.Save();
    }

    private void UiLanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_uiLangBoxSync || !IsLoaded || UiLanguageBox.SelectedValue is not string newUi)
            return;

        var prevDefault = TranslateTargets.FromUiLanguage(_uiLangSyncAnchor);
        var newDefault = TranslateTargets.FromUiLanguage(newUi);
        _uiLangSyncAnchor = newUi;

        _settings.UiLanguage = newUi;
        Loc.Apply(newUi);

        if (TranslateTargetBox.SelectedValue is string cur
            && string.Equals(TranslateTargets.Normalize(cur), prevDefault, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(prevDefault, newDefault, StringComparison.OrdinalIgnoreCase))
        {
            SelectComboValue(TranslateTargetBox, newDefault, newDefault);
        }

        PopulateCombos();
        RefreshNextButton();
        BackButton.Content = Loc.Get("Wizard.Back");
        SkipButton.Content = Loc.Get("Wizard.Skip");
        if (_step == 1)
            RefreshInstallUi();
        else if (_step == 2)
            RefreshDoneSummary();

        _settings.Save();
    }

    private void ShowStep(int step)
    {
        _step = step;
        PrefsPanel.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
        InstallPanel.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        DonePanel.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;

        StyleStep(StepPrefsPill, StepPrefsLabel, 0);
        StyleStep(StepInstallPill, StepInstallLabel, 1);
        StyleStep(StepDonePill, StepDoneLabel, 2);

        BackButton.Visibility = step > 0 && !_busy ? Visibility.Visible : Visibility.Collapsed;
        SkipButton.Visibility = !_busy ? Visibility.Visible : Visibility.Collapsed;
        RefreshNextButton();

        if (step == 1)
            RefreshInstallUi();
        else if (step == 2)
        {
            if (!_assocChoiceInitialized)
            {
                AssociatePlaybackBox.IsChecked = true;
                _assocChoiceInitialized = true;
            }
            AssocError.Visibility = Visibility.Collapsed;
            RefreshDoneSummary();
        }
    }

    private void RefreshNextButton()
    {
        if (_busy)
        {
            NextButton.Content = Loc.Get("Wizard.CancelInstall");
            NextButton.IsEnabled = true;
            return;
        }

        // Install step stays 「下一步」— download is only via DownloadAllButton (never blocks continue).
        NextButton.Content = Loc.Get(_step == 2 ? "Wizard.Finish" : "Wizard.Next");
        NextButton.IsEnabled = true;
    }

    private void StyleStep(Border pill, TextBlock label, int index)
    {
        var active = _step == index;
        pill.Background = active
            ? (Brush)FindResource("NavSelectedBrush")
            : Brushes.Transparent;
        label.Foreground = (Brush)FindResource(active ? "AccentBrush" : "MutedBrush");
        label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void Caption_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => WindowChromeUtil.DragOrToggle(this, e, allowMaximize: false);

    private void Close_Click(object sender, RoutedEventArgs e)
        => SkipAndClose();

    private void Skip_Click(object sender, RoutedEventArgs e)
        => SkipAndClose();

    private void SkipAndClose()
    {
        if (_busy) return;
        ApplyPreferencesToSettings();
        SetupWizard.MarkComplete(_settings);
        DialogResult = false;
        _allowClose = true;
        Close();
    }

    private void RefreshInstallUi()
    {
        _detect = SetupWizard.Detect(_settings);
        MpvStatusLine.Text = Loc.Get(_detect.HasMpv ? "Wizard.Install.MpvReady" : "Wizard.Install.MpvMissing");
        AsrStatusLine.Text = Loc.Get(_detect.HasAsrModel ? "Wizard.Install.AsrReady" : "Wizard.Install.AsrMissing");
        MtStatusLine.Text = _settings.TranslateEnabled
            ? Loc.Get(_detect.HasLlamaRuntime && _detect.HasGguf
                ? "Wizard.Install.MtReady"
                : "Wizard.Install.MtMissing")
            : Loc.Get("Wizard.Install.MtSkipped");

        var needCore = SetupWizard.NeedsInstall(_settings);
        var needMt = SetupWizard.NeedsOptionalMtInstall(_settings);
        var need = needCore || needMt;
        DownloadAllButton.Visibility = need && !_busy ? Visibility.Visible : Visibility.Collapsed;
        DownloadAllButton.IsEnabled = need && !_busy && CanStartInstall();

        InstallBlockHint.Visibility = Visibility.Collapsed;
        if (!_detect.HasMpv && FirstRunHelp.FindFetchMpvScript() is null)
        {
            InstallBlockHint.Text = Loc.Get("Wizard.Mpv.NoScript");
            InstallBlockHint.Visibility = Visibility.Visible;
        }
        else if (need && !_busy)
        {
            InstallBlockHint.Text = Loc.Get(needCore
                ? "Wizard.Install.BlockHintOptional"
                : "Wizard.Install.MtOptionalHint");
            InstallBlockHint.Visibility = Visibility.Visible;
        }

        RefreshNextButton();
    }

    private bool CanStartInstall()
    {
        if (_detect.HasMpv)
            return true;
        return FirstRunHelp.FindFetchMpvScript() is not null;
    }

    private void RefreshDoneSummary()
    {
        _detect = SetupWizard.Detect(_settings);
        var lines = new List<string>
        {
            Loc.Get(_detect.HasMpv ? "Wizard.Done.MpvOk" : "Wizard.Done.MpvMissing"),
            Loc.Get(_detect.HasAsrModel ? "Wizard.Done.AsrOk" : "Wizard.Done.AsrMissing"),
        };

        if (_settings.TranslateEnabled)
        {
            lines.Add(Loc.Get(_detect.HasLlamaRuntime ? "Wizard.Done.MtRuntimeOk" : "Wizard.Done.MtRuntimeMissing"));
            lines.Add(Loc.Get(_detect.HasGguf ? "Wizard.Done.MtGgufOk" : "Wizard.Done.MtGgufMissing"));
        }
        else
        {
            lines.Add(Loc.Get("Wizard.Done.MtDisabled"));
        }

        lines.Add(Loc.Get(AssociatePlaybackBox.IsChecked == true ? "Wizard.Done.AssocOn" : "Wizard.Done.AssocOff"));
        DoneSummary.Text = string.Join(Environment.NewLine, lines);
    }

    private void RefreshPreferenceGates()
    {
        TranslateTargetPanel.IsEnabled = TranslateBox.IsChecked == true;
        MtStatusLine.Visibility = Visibility.Visible;
    }

    private void Pref_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshPreferenceGates();
        if (_step == 1)
            RefreshInstallUi();
        else if (_step == 2)
            RefreshDoneSummary();
    }

    private void DoneChoiceBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _step != 2) return;
        AssocError.Visibility = Visibility.Collapsed;
        RefreshDoneSummary();
    }

    private bool TryApplyPlaybackAssociationChoice()
    {
        AssocError.Visibility = Visibility.Collapsed;
        if (AssociatePlaybackBox.IsChecked != true)
            return true;

        var r = SetupWizard.ApplyPlaybackAssociations(_settings);
        if (r.Failed == 0 && string.IsNullOrWhiteSpace(r.LastError))
        {
            PlayerLog.Write(Loc.Format("Settings.Association.ApplyOk", r.Succeeded));
            return true;
        }

        var suffix = string.IsNullOrWhiteSpace(r.LastError) ? "" : " · " + r.LastError;
        var detail = r.Succeeded == 0 && !string.IsNullOrWhiteSpace(r.LastError)
            ? r.LastError
            : Loc.Format("Settings.Association.ApplyPartial", r.Succeeded, r.Failed, suffix);
        PlayerLog.Write(detail);
        if (r.Succeeded > 0)
            return true;

        AssocError.Text = detail;
        AssocError.Visibility = Visibility.Visible;
        return false;
    }

    private async void DownloadAll_Click(object sender, RoutedEventArgs e)
        => await RunInstallAsync(advanceOnSuccess: false);

    private async Task RunInstallAsync(bool advanceOnSuccess)
    {
        if (_busy) return;

        if (!SetupWizard.NeedsInstall(_settings) && !SetupWizard.NeedsOptionalMtInstall(_settings))
        {
            if (advanceOnSuccess)
                ShowStep(2);
            else
                RefreshInstallUi();
            return;
        }

        if (!CanStartInstall())
        {
            InstallBlockHint.Text = Loc.Get("Wizard.Mpv.NoScript");
            InstallBlockHint.Visibility = Visibility.Visible;
            if (advanceOnSuccess)
                ShowStep(2);
            return;
        }

        SetBusy(true);
        InstallProgress.Text = Loc.Get("Wizard.Install.Downloading");
        InstallBlockHint.Visibility = Visibility.Collapsed;
        DownloadAllButton.Visibility = Visibility.Collapsed;
        _workCts = new CancellationTokenSource();
        try
        {
            await SetupWizard.EnsureAllComponentsAsync(
                _settings,
                msg => Dispatcher.BeginInvoke(() => InstallProgress.Text = msg),
                line =>
                {
                    PlayerLog.Write(line);
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                            InstallProgress.Text = line;
                    });
                },
                _workCts.Token);
            _detect = SetupWizard.Detect(_settings);
            InstallProgress.Text = Loc.Get("Wizard.Install.Ready");
            if (advanceOnSuccess)
                ShowStep(2);
            else
                RefreshInstallUi();
        }
        catch (OperationCanceledException)
        {
            InstallProgress.Text = Loc.Get("Wizard.Cancelled");
            RefreshInstallUi();
        }
        catch (Exception ex)
        {
            InstallProgress.Text = Loc.Format("Wizard.Install.Failed", ex.Message);
            RefreshInstallUi();
        }
        finally
        {
            SetBusy(false);
            RefreshInstallUi();
            DisposeWorkCts();
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        BackButton.IsEnabled = !busy;
        SkipButton.IsEnabled = !busy;
        SkipButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        UiLanguageBox.IsEnabled = !busy;
        DownloadAllButton.IsEnabled = !busy && CanStartInstall();
        RefreshNextButton();
    }

    private void DisposeWorkCts()
    {
        _workCts?.Dispose();
        _workCts = null;
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _step <= 0) return;
        ShowStep(_step - 1);
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            _workCts?.Cancel();
            return;
        }

        if (_step == 0)
        {
            ApplyPreferencesToSettings();
            ShowStep(1);
            return;
        }

        if (_step == 1)
        {
            ShowStep(2);
            return;
        }

        FinishAndClose(success: true);
    }

    private void FinishAndClose(bool success)
    {
        if (_busy) return;
        if (_step == 2 && !TryApplyPlaybackAssociationChoice())
            return;

        ApplyPreferencesToSettings();
        SetupWizard.MarkComplete(_settings);
        DialogResult = success;
        _allowClose = true;
        Close();
    }

    private async void SetupWizardWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose) return;

        if (_busy)
        {
            e.Cancel = true;
            _workCts?.Cancel();
            for (var i = 0; i < 80 && _busy; i++)
                await Task.Delay(50).ConfigureAwait(true);
            ApplyPreferencesToSettings();
            SetupWizard.MarkComplete(_settings);
            _allowClose = true;
            await Dispatcher.InvokeAsync(Close, System.Windows.Threading.DispatcherPriority.Background);
            return;
        }

        // X close = skip: dismiss tips so the wizard does not loop.
        ApplyPreferencesToSettings();
        SetupWizard.MarkComplete(_settings);
        _allowClose = true;
    }

    private static void SelectComboValue(ComboBox box, string value, string fallback)
    {
        box.SelectedValue = value;
        if (box.SelectedItem is null)
            box.SelectedValue = fallback;
    }
}
