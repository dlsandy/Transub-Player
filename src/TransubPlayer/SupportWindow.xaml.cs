using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;
using TransubPlayer.Services;

namespace TransubPlayer;

public partial class SupportWindow : Window
{
    private SupportWindow()
    {
        InitializeComponent();
        WindowChrome.SetWindowChrome(this, WindowChromeUtil.Create(32, canResize: false));
    }

    public static void Show(Window owner)
    {
        var win = new SupportWindow { Owner = owner };
        win.ShowDialog();
    }

    private void Caption_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => WindowChromeUtil.DragOrToggle(this, e, allowMaximize: false);

    private void OpenAfdian_Click(object sender, RoutedEventArgs e)
        => ProjectSupport.OpenAfdian();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
