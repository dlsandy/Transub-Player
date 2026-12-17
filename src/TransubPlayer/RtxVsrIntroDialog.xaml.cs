using System.Windows;

namespace TransubPlayer;

public partial class RtxVsrIntroDialog : Window
{
    public RtxVsrIntroDialog()
    {
        InitializeComponent();
    }

    private void Enable_Click(object sender, RoutedEventArgs e)
        => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e)
        => DialogResult = false;
}
