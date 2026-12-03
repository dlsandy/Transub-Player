using System.Windows;
using TransubPlayer.Services;

namespace TransubPlayer;

public partial class ColorGradeWindow : Window
{
    public ColorGradeWindow(
        AppSettings settings,
        Action<ColorGradeParams> apply,
        Action reset,
        Action<string?>? applyLut = null,
        Func<(string? Path, bool FromSidecar)>? getLutState = null,
        Action<bool>? setLutAutoSidecar = null)
    {
        InitializeComponent();
        PanelHost.Bind(settings, apply, reset, applyLut, getLutState, setLutAutoSidecar);
        Closed += (_, _) => PanelHost.FlushPending();
    }

    public event Action? Saved
    {
        add => PanelHost.Saved += value;
        remove => PanelHost.Saved -= value;
    }

    public event Action? LutChanged
    {
        add => PanelHost.LutChanged += value;
        remove => PanelHost.LutChanged -= value;
    }

    public void ReloadFromSettings() => PanelHost.ReloadFromSettings();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
