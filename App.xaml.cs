using System.Windows;

namespace WindowsDiagnosticsApp
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            mainWindow.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            (MainWindow as MainWindow)?.Dispose();
            base.OnExit(e);
        }
    }
}
