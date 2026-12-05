using System.Windows;

namespace DespaiR.Installer;

public partial class MainWindow : Window
{
    private bool busy;

    public MainWindow()
    {
        InitializeComponent();
        LocationText.Text = Program.DefaultDirectory;
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private async void CheckClick(object sender, RoutedEventArgs e) => await Run("--check");
    private async void UpdateClick(object sender, RoutedEventArgs e) => await Run("--update");
    private async void LaunchClick(object sender, RoutedEventArgs e) => await Run("--launch");

    private async Task Run(string mode)
    {
        busy = true;
        CheckButton.IsEnabled = UpdateButton.IsEnabled = LaunchButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        StatusText.Foreground = System.Windows.Media.Brushes.White;
        StatusText.Text = "Working…";
        try
        {
            IProgress<string> progress = new Progress<string>(message => StatusText.Text = message);
            await Task.Run(() => Program.RunAsync(mode, Program.DefaultDirectory, progress.Report));
            if (mode == "--launch") StatusText.Text = "Runtime launched.";
        }
        catch (Exception ex)
        {
            StatusText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 157, 157));
            StatusText.Text = "Error: " + ex.Message;
        }
        finally
        {
            busy = false;
            Progress.Visibility = Visibility.Collapsed;
            CheckButton.IsEnabled = UpdateButton.IsEnabled = LaunchButton.IsEnabled = true;
        }
    }
}
