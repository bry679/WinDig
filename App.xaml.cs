using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace WindowsDiagnosticsApp
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Keep the app alive if an async event handler or background task throws unexpectedly.
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            mainWindow.Show();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;

            if (MainWindow is MainWindow window)
            {
                window.ReportUnexpectedError(e.Exception);
            }
            else
            {
                MessageBox.Show(e.Exception.Message, "FragDrive", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            (MainWindow as MainWindow)?.Dispose();
            base.OnExit(e);
        }
    }
}
