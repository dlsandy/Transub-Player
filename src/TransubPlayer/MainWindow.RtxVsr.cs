using System.Windows;
using TransubPlayer.Localization;
using TransubPlayer.Services;
using TransubPlayer.Services.Libmpv;

namespace TransubPlayer;

public partial class MainWindow
{
    private bool _suppressRtxVsrToggle;

    private static bool IsRtxVsrHardwareOk()
        => RtxVsrPlanner.IsGpuEligible() && !RtxVsrPlanner.IsRemoteSession();

    /// <summary>
    /// Unsupported GPUs: keep the caption toggle visible and clickable so we can
    /// show a tip dialog; never leave it checked.
    /// </summary>
    private void RefreshRtxVsrToggle()
    {
        if (RtxVsrToggle is null) return;

        RtxVsrToggle.Visibility = Visibility.Visible;

        if (!IsRtxVsrHardwareOk())
        {
            if (_settings.RtxVsrEnabled)
            {
                _settings.RtxVsrEnabled = false;
                _settings.SaveSoon();
                try { _preview?.ApplyRtxVsrSetting(false); }
                catch { /* ignore */ }
            }

            RevertRtxVsrToggle(false);
            return;
        }

        var on = _settings.RtxVsrEnabled;
        if (RtxVsrToggle.IsChecked == on) return;
        RevertRtxVsrToggle(on);
    }

    /// <summary>Call from chrome enable path — unsupported HW stays clickable for the tip.</summary>
    private void SetRtxVsrToggleEnabled(bool mediaReady)
    {
        if (RtxVsrToggle is null) return;
        RtxVsrToggle.IsEnabled = !IsRtxVsrHardwareOk() || mediaReady;
    }

    private void RtxVsrToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressRtxVsrToggle || RtxVsrToggle is null) return;

        var wantOn = RtxVsrToggle.IsChecked == true;

        if (wantOn && !IsRtxVsrHardwareOk())
        {
            RevertRtxVsrToggle(false);
            ShowRtxVsrUnsupportedDialog();
            return;
        }

        if (wantOn == _settings.RtxVsrEnabled) return;

        if (wantOn)
        {
            if (UserTips.ShouldShow(_settings, UserTips.RtxVsrIntro))
            {
                var dlg = new RtxVsrIntroDialog { Owner = this };
                if (dlg.ShowDialog() != true)
                {
                    RevertRtxVsrToggle(false);
                    return;
                }

                UserTips.Dismiss(_settings, UserTips.RtxVsrIntro);
            }
        }

        _settings.RtxVsrEnabled = wantOn;
        _settings.SaveSoon();
        _preview?.ApplyRtxVsrSetting(wantOn);

        var status = _preview?.DescribeRtxVsrStatus()
                     ?? (wantOn ? Loc.Get("RtxVsr.Osd.On") : Loc.Get("RtxVsr.Osd.Off"));
        _preview?.ShowOsd(status, 2800);
        if (wantOn)
            SetStatus(status);
    }

    private void ShowRtxVsrUnsupportedDialog()
    {
        MessageBox.Show(
            this,
            Loc.Get("RtxVsr.Unsupported.Body"),
            Loc.Get("RtxVsr.Unsupported.Title"),
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void RevertRtxVsrToggle(bool on)
    {
        if (RtxVsrToggle is null) return;
        _suppressRtxVsrToggle = true;
        try { RtxVsrToggle.IsChecked = on; }
        finally { _suppressRtxVsrToggle = false; }
    }
}
