using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SqlPlanVisualizer.Core.Practice;
using SqlPlanVisualizer.Core.Visualization;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.Views;
using SqlPlanVisualizer.Desktop.Views.OptimizationPreview;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;
namespace SqlPlanVisualizer.Desktop.Tests;

public class PracticeViewTests
{
    [Fact]
    public void GuidedSessionSupportsNodeClicksChoicesRetryAndReview()
    {
        OnSta(window =>
        {
            var picker = (ComboBox)window.PracticeContent.FindName("ExercisePicker");
            var graph = (PlanGraphView)window.PracticeContent.FindName("Graph");
            Assert.True(graph.IsExercise);
            Assert.False(graph.ShowDetails);
            Assert.DoesNotContain(Descendants(graph).OfType<Button>(), b => b.Content is StackPanel && b.ToolTip is string);
            Snapshot(window, "practice-start");
            foreach (var q in window.Session.Exercises)
            {
                picker.SelectedItem = q;
                Layout(window);
                Assert.Equal(q.Question, ((TextBlock)window.PracticeContent.FindName("QuestionText")).Text);
                Assert.False(((Button)window.PracticeContent.FindName("SubmitButton")).IsEnabled);
                if (q.Kind == "node")
                {
                    var target = PlanGraph.Build(graph.Result!.Pair.Plan.Root).Nodes.Single(n => n.Path == q.Answer);
                    var canvas = (Canvas)graph.FindName("GraphCanvas");
                    var card = canvas.Children.OfType<Border>().Single(c => Canvas.GetLeft(c) == target.X && Canvas.GetTop(c) == target.Y);
                    var button = Descendants(card).OfType<Button>().Single(b => b.Content is StackPanel);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Contains(target.Node.NodeType, ((TextBox)window.PracticeContent.FindName("RawData")).Text);
                }
                else
                {
                    var choices = ((StackPanel)window.PracticeContent.FindName("AnswersPanel")).Children.OfType<RadioButton>();
                    choices.Single(r => (string)r.Tag == q.Answer).IsChecked = true;
                }
                Click(window, "SubmitButton");
                Layout(window);
                Assert.Contains(q.Explanation, ((TextBlock)window.PracticeContent.FindName("FeedbackText")).Text);
                if (q.ComparisonPlan is not null)
                    Snapshot(window, "practice-comparison");
            }
            Assert.Equal(16, window.Session.Score);
            Click(window, "FinishButton");
            Layout(window);
            Assert.True(window.Session.IsFinished);
            Assert.True(((TabItem)window.PracticeContent.FindName("ResultsTab")).IsEnabled);
            Snapshot(window, "practice-results");
        });
    }
    [Fact]
    public void TestModeHidesHintsAndExplanationsUntilCompletion()
    {
        OnSta(window =>
        {
            Descendants((DependencyObject)window.Window.Content).OfType<Button>().Single(b => b.Content as string == "Új tudáspróba — önállóan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Assert.Equal(PracticeMode.Test, window.Session.Mode);
            Assert.Equal(Visibility.Collapsed, ((Button)window.PracticeContent.FindName("HintButton")).Visibility);
            var picker = (ComboBox)window.PracticeContent.FindName("ExercisePicker");
            var q = window.Session.Exercises.First(e => e.Kind == "choice");
            picker.SelectedItem = q;
            Layout(window);
            ((StackPanel)window.PracticeContent.FindName("AnswersPanel")).Children.OfType<RadioButton>().First().IsChecked = true;
            Click(window, "SubmitButton");
            Layout(window);
            Assert.DoesNotContain(q.Explanation, ((TextBlock)window.PracticeContent.FindName("FeedbackText")).Text);
            Assert.Equal(Visibility.Collapsed, ((Button)window.PracticeContent.FindName("ArticleButton")).Visibility);
            Assert.False(((Button)window.PracticeContent.FindName("SubmitButton")).IsEnabled);
            Assert.All(((StackPanel)window.PracticeContent.FindName("AnswersPanel")).Children.OfType<RadioButton>(), r => Assert.False(r.IsEnabled));
            picker.SelectedIndex = 0;
            picker.SelectedItem = q;
            Layout(window);
            Assert.False(((Button)window.PracticeContent.FindName("SubmitButton")).IsEnabled);
            Snapshot(window, "practice-test");
        });
    }
    [Fact]
    public void NavigationTracksRecordedAnswersWithoutRevealingCorrectness()
    {
        OnSta(window =>
        {
            var picker = (ComboBox)window.PracticeContent.FindName("ExercisePicker");
            var progress = (ProgressBar)window.PracticeContent.FindName("ProgressBar");
            var navigation = (WrapPanel)window.PracticeContent.FindName("QuestionNavigation");
            Assert.Equal(16, navigation.Children.Count);
            Assert.Equal(0, progress.Value);
            var q = window.Session.Exercises.First(e => e.Kind == "choice");
            picker.SelectedItem = q;
            ((StackPanel)window.PracticeContent.FindName("AnswersPanel")).Children.OfType<RadioButton>().First().IsChecked = true;
            Click(window, "SubmitButton");
            Assert.Equal(1, progress.Value);
            Assert.Single(navigation.Children.OfType<Button>().Where(b => b.Content.ToString()!.Contains("✓")));
            Click(window, "UnansweredButton");
            Assert.Null(window.Session.First(((PracticeExercise)picker.SelectedItem).Id));
            navigation.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(0, picker.SelectedIndex);
        });
    }
    private sealed class PracticeHost
    {
        public OptimizationPreviewWindow Window { get; } = new();
        public PracticeView PracticeContent => (PracticeView)Window.FindName("EmbeddedPractice");
        public PracticeSession Session => PracticeContent.Session;
        public PracticeHost() => ((QuickOptimizationViewModel)Window.DataContext).SelectedTabIndex = 6;
    }

    private static void Click(PracticeHost window, string name)
    {
        var button = (Button)window.PracticeContent.FindName(name);
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static void OnSta(Action<PracticeHost> action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            PracticeHost? window = null;
            try
            {
                window = new();
                Layout(window);
                action(window);
                Layout(window, 1000, 650);
            }
            catch (Exception ex) { error = ex; }
            finally
            {
                if (window is not null)
                {
                    foreach (var q in window.Session.Exercises.Where(q => window.Session.First(q.Id) is null))
                        window.Session.Submit(q.Id, q.Answer);
                    window.Session.Finish();
                    window.Window.Close();
                }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)));
        if (error is not null)
            throw error;
    }
    private static void Layout(PracticeHost w, double width = 1360, double height = 900)
    {
        var root = (FrameworkElement)w.Window.Content;
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        w.Window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        root.UpdateLayout();
    }
    private static void Snapshot(PracticeHost w, string name)
    {
        var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        if (workspace is null)
            return;
        var root = (FrameworkElement)w.Window.Content;
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var dir = Path.Combine(workspace, "TestResults", "Windows", "knowledge");
        Directory.CreateDirectory(dir);
        using var file = File.Create(Path.Combine(dir, name + ".png"));
        encoder.Save(file);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var item in Descendants(child))
                yield return item;
        }
    }
}
