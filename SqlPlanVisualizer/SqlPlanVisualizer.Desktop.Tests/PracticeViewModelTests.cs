using SqlPlanVisualizer.Core.Practice;
using SqlPlanVisualizer.Core.Visualization;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class PracticeViewModelTests
{
    [Fact]
    public void NodeSelectionSurvivesNavigationAndProducesTheExpectedResultLabel()
    {
        var vm = new PracticeViewModel();
        var question = vm.Session.Exercises.Single(e => e.Id == "repeat");
        vm.Current = question;
        var node = PlanGraph.Build(vm.Plan!.Pair.Plan.Root).Nodes.Single(n => n.Path == question.Answer).Node;
        vm.ChooseNode(node);
        Assert.Same(node, vm.DraftNode);
        vm.Submit();
        Assert.True(vm.FeedbackCorrect);

        vm.MoveToUnanswered();
        vm.Current = question;
        var restored = PlanGraph.Build(vm.Plan!.Pair.Plan.Root).Nodes.Single(n => n.Path == question.Answer).Node;
        Assert.Same(restored, vm.DraftNode);
        Assert.NotSame(node, restored);
        foreach (var exercise in vm.Session.Exercises.Where(e => vm.Session.First(e.Id) is null))
            vm.Session.Submit(exercise.Id, exercise.Answer);
        vm.Finish();
        var result = Assert.Single(vm.Results.Where(r => r.Title.StartsWith(question.Title)));
        Assert.Equal("Első válasz: " + node.NodeType + " • order_items", result.FirstAnswer);
        Assert.Equal("Helyes válasz: " + node.NodeType + " • order_items", result.CorrectAnswer);
    }

    [Fact]
    public void NavigationPreservesDraftWithoutRecordingAnAnswer()
    {
        var vm = new PracticeViewModel();
        var question = vm.Session.Exercises.First(e => e.Kind == "choice");
        vm.Current = question;
        vm.SelectedAnswer = question.Options[0].Id;
        vm.MoveToUnanswered();
        vm.Current = question;
        Assert.Equal(question.Options[0].Id, vm.SelectedAnswer);
        Assert.Equal(question.Options[0].Id, Assert.Single(vm.Answers.Where(answer => answer.IsSelected)).Id);
        Assert.True(vm.CanSubmit);
        Assert.True(vm.HasProgress);
        Assert.Equal(0, vm.Session.Answered);
    }

    [Fact]
    public void TestModeLocksRecordedAnswerAndHidesHelp()
    {
        var vm = new PracticeViewModel();
        vm.Reset(PracticeMode.Test);
        var question = vm.Session.Exercises.First(e => e.Kind == "choice" && e.Options.Length > 1);
        vm.Current = question;
        vm.SelectedAnswer = question.Options[0].Id;
        vm.Submit();
        vm.SelectedAnswer = question.Options[1].Id;
        vm.Hint();
        Assert.Equal(question.Options[0].Id, vm.SelectedAnswer);
        Assert.False(vm.CanAnswer);
        Assert.False(vm.CanSubmit);
        Assert.False(vm.CanHint);
        Assert.False(vm.CanShowArticle);
        Assert.Null(vm.FeedbackCorrect);
        Assert.Equal("Válasz rögzítve", vm.FeedbackTitle);
        Assert.Empty(vm.FeedbackText);
        Assert.False(vm.Session.HasHint(question.Id));
    }

    [Fact]
    public void GuidedRetryKeepsFirstScoreAndResetClearsResultAndDrafts()
    {
        var vm = new PracticeViewModel();
        var question = vm.Session.Exercises.First(e => e.Kind == "choice");
        vm.Current = question;
        vm.SelectedAnswer = question.Options.First(o => o.Id != question.Answer).Id;
        vm.Submit();
        Assert.False(vm.FeedbackCorrect);
        Assert.Equal("Helytelen", vm.FeedbackTitle);
        Assert.Equal(question.Options.Single(o => o.Id == vm.SelectedAnswer).Feedback, vm.FeedbackText);
        vm.SelectedAnswer = question.Answer;
        Assert.False(vm.HasFeedback);
        vm.Submit();
        Assert.True(vm.FeedbackCorrect);
        Assert.Equal("Helyes", vm.FeedbackTitle);
        Assert.Equal(question.Explanation, vm.FeedbackText);
        Assert.False(vm.Session.First(question.Id)!.Correct);
        Assert.True(vm.Session.Latest(question.Id)!.Correct);
        foreach (var e in vm.Session.Exercises.Where(e => vm.Session.First(e.Id) is null)) vm.Session.Submit(e.Id, e.Answer);
        vm.Finish();
        Assert.Equal(vm.Session.Exercises.Count, vm.Results.Count);
        Assert.False(vm.CanAnswer);
        Assert.NotEmpty(vm.Results.Single(r => r.ArticleId == question.ArticleId && r.Title.StartsWith(question.Title)).Feedback);
        vm.Reset(PracticeMode.Guided);
        Assert.Empty(vm.Results);
        Assert.False(vm.HasProgress);
        Assert.Null(vm.SelectedAnswer);
        Assert.False(vm.CanSubmit);
    }
}
