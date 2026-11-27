using System.Windows;

namespace Underrail.Campaign.Editor
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (s, a) =>
            {
                MessageBox.Show(a.Exception.ToString(), "Unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
                a.Handled = true;
            };
        }
    }
}
