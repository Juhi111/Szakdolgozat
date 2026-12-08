using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using SqlPlanVisualizer.Desktop.Views.OptimizationPreview;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineBatchViewTests
{
    [Fact]
    public Task CompletedBatchShowsNextStepAndBothButtonsOpenTheExistingMeasurement() => OnStaAsync(async () =>
    {
        var (vm, measurementCalls) = await RoutineBatchViewModelTests.CreateMeasuredForPresentationAsync();
        var expected = Assert.Single(Assert.Single(vm.Items).Cards).Comparison;
        var opened = new List<SqlRewriteComparison>();
        vm.OpenComparison = comparison => opened.Add(comparison);
        var window = new OptimizationPreviewWindow();
        try
        {
            var tabs = (TabControl)window.FindName("ScreenTabs");
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedTabIndex = 7;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(tabs.SelectedContent);
            view.DataContext = vm;
            Layout(window);
            Assert.Contains(Descendants(view).OfType<TextBlock>(), text => text.Text == vm.NextStep);
            Assert.Equal(Visibility.Visible, ((Border)view.FindName("BatchNextStepPanel")).Visibility);
            var openItem = Assert.Single(Descendants(view).OfType<Button>().Where(button => Equals(button.Content, "Mért tervek megnyitása")));
            var openVariant = Assert.Single(Descendants(view).OfType<Button>().Where(button => Equals(button.Content, "Ennek a változatnak a mért tervei")));
            Assert.True(openItem.IsEnabled); Assert.True(openVariant.IsEnabled);
            Assert.NotNull(openItem.Command);
            openItem.Command.Execute(null);
            openVariant.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, opened.Count);
            Assert.All(opened, comparison => Assert.Same(expected, comparison));
            Assert.Equal(1, measurementCalls());
            SaveSnapshot((FrameworkElement)window.Content);
            vm.Items[0].Parameters[0].SqlValue = "7";
            Layout(window);
            Assert.False(openItem.IsEnabled);
            Assert.Equal(Visibility.Collapsed, ((Border)view.FindName("BatchNextStepPanel")).Visibility);
        }
        finally { window.Close(); }
    });

    private static void Layout(Window window)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(1180, 780));
        content.Arrange(new Rect(0, 0, 1180, 780));
        content.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        content.UpdateLayout();
    }
    private static void SaveSnapshot(FrameworkElement content)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        var bitmap = new RenderTargetBitmap(1180, 780, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(186, 203, 216)), null, new Rect(0, 0, 1180, 780));
            context.DrawImage(bitmap, new Rect(0, 0, 1180, 780));
        }
        var composed = new RenderTargetBitmap(1180, 780, 96, 96, PixelFormats.Pbgra32);
        composed.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(composed));
        string directory = Path.Combine(workspace, "TestResults", "Windows", "preview");
        Directory.CreateDirectory(directory);
        using var output = File.Create(Path.Combine(directory, "batch-measurement-next-step.png"));
        encoder.Save(output);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
    private static Task OnStaAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await action(); completion.TrySetResult(); }
                catch (Exception ex) { completion.TrySetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }
}
