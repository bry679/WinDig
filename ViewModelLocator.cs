using WindowsDiagnosticsApp.Models;

namespace WindowsDiagnosticsApp
{
    public static class ViewModelLocator
    {
        private static readonly DiagnosticResultViewModel _viewModel = new();

        public static DiagnosticResultViewModel GetViewModel() => _viewModel;
    }
}
