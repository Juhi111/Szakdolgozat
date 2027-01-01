using System.Windows;

namespace SqlPlanVisualizer.Desktop
{
    public partial class App : Application
    {
        /// <summary>Beköti a nem kezelt UI- és folyamathibák naplózását, majd beállítja a WPF szövegkijelölését.</summary>
        public App()
        {
            DispatcherUnhandledException += (_, e) => SqlPlanVisualizer.Infrastructure.Diagnostics.DiagnosticLog.Default.Write("UnhandledUI", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception error)
                    SqlPlanVisualizer.Infrastructure.Diagnostics.DiagnosticLog.Default.Write("UnhandledProcess", error);
            };
            AppContext.SetSwitch("Switch.System.Windows.Controls.Text.UseAdornerForTextboxSelectionRendering", false);
        }
    }
}
