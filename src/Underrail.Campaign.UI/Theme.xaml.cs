using System.Windows;

namespace Underrail.Campaign.UI
{
    /// <summary>Caption buttons of the custom window frame (style ChromeWindow).</summary>
    public partial class Theme : ResourceDictionary
    {
        public Theme() => InitializeComponent();

        private static Window Of(object sender) => Window.GetWindow((DependencyObject)sender);

        private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(Of(sender));

        private void OnMaximize(object sender, RoutedEventArgs e)
        {
            var w = Of(sender);
            if (w.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(w);
            else SystemCommands.MaximizeWindow(w);
        }

        private void OnClose(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(Of(sender));

        private void OnAbout(object sender, RoutedEventArgs e) => About.Show(Of(sender));
    }
}
