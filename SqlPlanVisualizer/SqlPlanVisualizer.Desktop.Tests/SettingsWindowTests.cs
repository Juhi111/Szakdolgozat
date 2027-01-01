using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Views;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using Xunit;
using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class SettingsWindowTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public Task ClosingDuringSettingsIoIgnoresLateCompletion(bool loading, bool fails) => OnStaAsync(async () =>
    {
        var service = new DelayedSettingsService(loading);
        var window = new SettingsWindow(service);
        var errors = new List<Exception>();
        var dispatcher = Dispatcher.CurrentDispatcher;
        DispatcherUnhandledExceptionEventHandler onError = (_, e) => { errors.Add(e.Exception); e.Handled = true; };
        dispatcher.UnhandledException += onError;
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var save = (Button)window.FindName("SaveButton");
            if (!loading)
            {
                Assert.True(save.IsEnabled);
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(1, service.SaveCalls);
            }
            Assert.False(save.IsEnabled);
            window.Close();

            service.Complete(fails);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

            Assert.Empty(errors);
            Assert.False(save.IsEnabled);
            Assert.False(((FrameworkElement)window.FindName("SettingsPanel")).IsEnabled);
            Assert.Equal(Visibility.Collapsed, ((Button)window.FindName("ResetButton")).Visibility);
            if (loading) Assert.Null(window.DataContext);
        }
        finally
        {
            dispatcher.UnhandledException -= onError;
            if (window.IsVisible) window.Close();
        }
    });

    private sealed class DelayedSettingsService(bool loading) : UserSettingsService
    {
        private readonly UserSettings _settings = new() { HistoryDirectory = Path.GetTempPath() };
        private readonly TaskCompletionSource<UserSettings> _load = new();
        private readonly TaskCompletionSource _save = new();
        public int SaveCalls { get; private set; }
        public override Task<UserSettings> LoadAsync() => loading ? _load.Task : Task.FromResult(_settings);
        public override Task SaveAsync(UserSettings settings) { SaveCalls++; return _save.Task; }
        public void Complete(bool fails)
        {
            if (loading)
            {
                if (fails) _load.SetException(new IOException("Load failed after close."));
                else _load.SetResult(_settings);
            }
            else if (fails) _save.SetException(new IOException("Save failed after close."));
            else _save.SetResult();
        }
    }
}
