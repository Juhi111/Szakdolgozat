using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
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
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ReturningToNodeQuestionRestoresDraftSelectionAndDetails(bool testMode, bool submit)
    {
        OnSta(window =>
        {
            if (testMode) Click(window, "TestButton");
            var view = window.PracticeContent;
            var picker = (ComboBox)view.FindName("ExercisePicker");
            var question = window.Session.Exercises.First(q => q.Title == "Rendezés lemezen");
            picker.SelectedItem = question;
            Layout(window);
            var graph = (PlanGraphView)view.FindName("Graph");
            var target = PlanGraph.Build(graph.Result!.Pair.Plan.Root).Nodes.Single(n => n.Path == question.Answer).Node;
            view.ViewModel.ChooseNode(target);
            if (submit) Click(window, "SubmitButton");
            int answered = window.Session.Answered, score = window.Session.Score;
            picker.SelectedItem = window.Session.Exercises.First(q => q != question);
            picker.SelectedItem = question;
            Layout(window);
            Assert.Same(view.ViewModel.DraftNode, graph.SelectedNode);
            Assert.Equal("Sort", graph.SelectedNode!.NodeType);
            Assert.Contains("Sort Method", ((TextBox)view.FindName("RawData")).Text);
            Assert.Equal(answered, window.Session.Answered);
            Assert.Equal(score, window.Session.Score);
            Assert.Equal(!testMode, view.ViewModel.CanSubmit);
        });
    }

    [Fact]
    public void SortQuestionShowsDiskEvidenceAndCompactFeedbackWithoutRevealingTheAnswerInAdvance()
    {
        OnSta(window =>
        {
            var practice = window.PracticeContent;
            var question = window.Session.Exercises.Single(q => q.Id == "sort-disk");
            ((ComboBox)practice.FindName("ExercisePicker")).SelectedItem = question;
            Layout(window);
            var graph = (PlanGraphView)practice.FindName("Graph");
            void Select(string type)
            {
                var card = Descendants(graph).OfType<Button>().Single(button => button.Content is StackPanel panel &&
                    panel.Children.OfType<TextBlock>().First().Text == type);
                card.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout(window);
            }
            Select("Sort");
            var raw = (TextBox)practice.FindName("RawData");
            Assert.Equal(Visibility.Visible, raw.Visibility);
            Assert.True(raw.ActualHeight > 0);
            Assert.Contains("Sort Method: external merge", raw.Text);
            Assert.Contains("Sort Space Type: Disk", raw.Text);
            Assert.DoesNotContain(Descendants(practice).OfType<Expander>(), e => Descendants(e).Contains(raw));
            Assert.Equal(0, window.Session.Answered);
            Select("Limit");
            Click(window, "SubmitButton");
            Layout(window);
            Assert.Equal("Helytelen", ((TextBlock)practice.FindName("FeedbackTitle")).Text);
            var feedback = (Border)practice.FindName("FeedbackBorder");
            Assert.Equal(Color.FromRgb(184, 59, 50), ((SolidColorBrush)feedback.BorderBrush).Color);
            Select("Sort");
            Click(window, "SubmitButton");
            Layout(window);
            Assert.Equal("Helyes", ((TextBlock)practice.FindName("FeedbackTitle")).Text);
            Assert.Equal(question.Explanation, ((TextBlock)practice.FindName("FeedbackText")).Text);
            Assert.Equal(Color.FromRgb(39, 128, 74), ((SolidColorBrush)feedback.BorderBrush).Color);
            Assert.Null(practice.FindName("SolutionButton"));
            Assert.Empty(((TextBlock)practice.FindName("HintText")).Text);
            Snapshot(window, "practice-sort-feedback");
        });
    }

    [Fact]
    public void QuestionNavigationRestoresUnsubmittedChoiceInTheTemplate()
    {
        OnSta(window =>
        {
            var picker = (ComboBox)window.PracticeContent.FindName("ExercisePicker");
            var questions = window.Session.Exercises.Where(q => q.Kind == "choice").Take(2).ToArray();
            picker.SelectedItem = questions[0];
            var choice = Answers(window).Last();
            string answer = (string)choice.Tag;
            choice.IsChecked = true;
            picker.SelectedItem = questions[1];
            Assert.All(Answers(window), radio => Assert.False(radio.IsChecked));
            picker.SelectedItem = questions[0];
            Assert.True(Answers(window).Single(radio => (string)radio.Tag == answer).IsChecked);
            Assert.Equal(0, window.Session.Answered);
            Assert.True(((Button)window.PracticeContent.FindName("SubmitButton")).IsEnabled);
        });
    }

    [Fact]
    public void NewSessionSelectsFirstQuestionAfterReplacingTheExerciseCollection()
    {
        OnSta(window =>
        {
            var picker = (ComboBox)window.PracticeContent.FindName("ExercisePicker");
            picker.SelectedIndex = 3;
            Click(window, "TestButton");
            Layout(window);
            Assert.Same(window.Session.Exercises[0], picker.SelectedItem);
            Assert.Equal(window.Session.Exercises[0].Question, ((TextBlock)window.PracticeContent.FindName("QuestionText")).Text);
            Assert.False(((Button)window.PracticeContent.FindName("SubmitButton")).IsEnabled);
            Assert.False(window.PracticeContent.HasProgress);
        });
    }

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
                    var choices = Answers(window);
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
            Click(window, "TestButton");
            Layout(window);
            Assert.Equal(PracticeMode.Test, window.Session.Mode);
            Assert.Equal(Visibility.Collapsed, ((Button)window.PracticeContent.FindName("HintButton")).Visibility);
            var picker = (ComboBox)window.PracticeContent.FindName("ExercisePicker");
            var q = window.Session.Exercises.First(e => e.Kind == "choice");
            picker.SelectedItem = q;
            Layout(window);
            Answers(window).First().IsChecked = true;
            Click(window, "SubmitButton");
            Layout(window);
            Assert.DoesNotContain(q.Explanation, ((TextBlock)window.PracticeContent.FindName("FeedbackText")).Text);
            Assert.Equal(Visibility.Collapsed, ((TextBlock)((System.Windows.Documents.Hyperlink)window.PracticeContent.FindName("ArticleLink")).Parent).Visibility);
            Assert.False(((Button)window.PracticeContent.FindName("SubmitButton")).IsEnabled);
            Assert.All(Answers(window), r => Assert.False(r.IsEnabled));
            picker.SelectedIndex = 0;
            picker.SelectedItem = q;
            Layout(window);
            Assert.False(((Button)window.PracticeContent.FindName("SubmitButton")).IsEnabled);
            Snapshot(window, "practice-test");
        });
    }
    [Fact]
    public void SingleQuestionSelectorKeepsRecordedProgressAndAnswers()
    {
        OnSta(window =>
        {
            var picker = (ComboBox)window.PracticeContent.FindName("ExercisePicker");
            var progress = (ProgressBar)window.PracticeContent.FindName("ProgressBar");
            Assert.Equal(16, picker.Items.Count);
            Assert.Null(window.PracticeContent.FindName("QuestionNavigation"));
            Assert.Equal(0, progress.Value);
            var q = window.Session.Exercises.First(e => e.Kind == "choice");
            picker.SelectedItem = q;
            var chosen = Answers(window).First();
            chosen.IsChecked = true;
            string answer = (string)chosen.Tag;
            Click(window, "SubmitButton");
            Assert.Equal(1, progress.Value);
            Click(window, "UnansweredButton");
            Assert.Null(window.Session.First(((PracticeExercise)picker.SelectedItem).Id));
            picker.SelectedItem = q;
            Assert.Equal(answer, window.Session.First(q.Id)!.Answer);
            Assert.True(Answers(window).Single(r => (string)r.Tag == answer).IsChecked);
            picker.SelectedIndex = 0;
            Click(window, "NextButton");
            Assert.Equal(1, picker.SelectedIndex);
            Click(window, "PreviousButton");
            Assert.Equal(0, picker.SelectedIndex);
        });
    }

    [Fact]
    public void KnowledgeTabNavigationPreservesThePracticeSessionAndUnsubmittedDraft()
    {
        OnSta(window =>
        {
            var practice = window.PracticeContent;
            var session = window.Session;
            var picker = (ComboBox)practice.FindName("ExercisePicker");
            var question = session.Exercises.First(q => q.Kind == "choice");
            picker.SelectedItem = question;
            var answer = Answers(window).First();
            answer.IsChecked = true;
            var vm = (QuickOptimizationViewModel)window.Window.DataContext;
            vm.SelectedScreen = Screen.Knowledge;
            Layout(window);
            vm.SelectedScreen = Screen.Practice;
            Layout(window);
            Assert.Same(practice, window.PracticeContent);
            Assert.Same(session, window.Session);
            Assert.Same(question, picker.SelectedItem);
            Assert.True(answer.IsChecked);
            Assert.True(((Button)practice.FindName("SubmitButton")).IsEnabled);
            Assert.Equal(0, session.Answered);
            Assert.True(practice.HasProgress);
        });
    }

    [Theory]
    [InlineData(1180, 780)]
    [InlineData(980, 700)]
    public void PracticeKeepsNodeDataVisibleWithoutShrinkingThePlan(double width, double height)
    {
        OnSta(window =>
        {
            Layout(window, width, height);
            var practice = window.PracticeContent;
            var graph = (PlanGraphView)practice.FindName("Graph");
            var details = (Border)practice.FindName("NodeDetailsPanel");
            var questionScroll = (ScrollViewer)practice.FindName("QuestionScroll");
            Descendants(graph).OfType<Button>().Single(b => Equals(b.Content, "Igazítás"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window, width, height);
            Snapshot(window, "practice-compact-" + width);
            Assert.Equal(Visibility.Visible, details.Visibility);
            Assert.True(graph.ActualHeight > 200, $"A mintaterv magassága: {graph.ActualHeight}");
            Assert.True(questionScroll.ActualWidth > 220, $"A kérdéspanel szélessége: {questionScroll.ActualWidth}");
            Assert.Equal(0, questionScroll.ScrollableWidth);
            var next = (Button)practice.FindName("UnansweredButton");
            var nextPosition = next.TranslatePoint(new Point(), practice);
            Assert.InRange(nextPosition.X + next.ActualWidth, 0, practice.ActualWidth);

            var planHeight = graph.ActualHeight;
            ((TextBox)practice.FindName("RawData")).Text = string.Join("\n", Enumerable.Repeat("Becsült és mért sorok: 100", 20));
            Layout(window, width, height);
            Snapshot(window, "practice-compact-details-" + width);
            Assert.True(details.ActualHeight <= 210, $"A műveletadatok magassága: {details.ActualHeight}");
            Assert.True(graph.ActualHeight > 200);
            Assert.Equal(planHeight, graph.ActualHeight);
            Assert.Contains(details, Descendants(questionScroll));
            Click(window, "TestButton");
            Layout(window, width, height);
            Assert.Equal(Visibility.Visible, details.Visibility);
            Assert.Equal(Visibility.Collapsed, ((Button)practice.FindName("HintButton")).Visibility);
            Snapshot(window, "practice-compact-test-" + width);
        });
    }
    private static RadioButton[] Answers(PracticeHost window)
    {
        Layout(window);
        return Descendants((ItemsControl)window.PracticeContent.FindName("AnswersPanel")).OfType<RadioButton>().ToArray();
    }

    private sealed class PracticeHost
    {
        public OptimizationPreviewWindow Window { get; } = new();
        public PracticeView PracticeContent => (PracticeView)Window.FindName("EmbeddedPractice");
        public PracticeSession Session => PracticeContent.Session;
        public PracticeHost() => ((QuickOptimizationViewModel)Window.DataContext).SelectedScreen = Screen.Practice;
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
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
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
    private static void Layout(PracticeHost w, double width = 1360, double height = 900) => WpfTestHelpers.Layout(w.Window, width, height);
}
