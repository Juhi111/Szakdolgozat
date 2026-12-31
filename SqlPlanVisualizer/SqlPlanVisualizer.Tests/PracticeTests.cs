using SqlPlanVisualizer.Core.Practice;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;
namespace SqlPlanVisualizer.Tests;

public class PracticeTests
{
    [Fact]
    public void TraversalKeepsGraphPathsAndOriginalNodeReferences()
    {
        var root = new PracticeNode
        {
            NodeType = "Append",
            Children = Enumerable.Range(1, 12).Select(i => new PracticeNode
            {
                NodeType = "Sort", RelationName = $"table_{i}",
                Children = [new() { NodeType = "Seq Scan", RelationName = $"table_{i}" }]
            }).ToArray()
        };
        var practiceNodes = PlanTraversal.WithPaths(root, n => n.Children).ToArray();
        Assert.Equal(25, practiceNodes.Length);
        Assert.Same(root, practiceNodes.Single(n => n.Path == "1").Node);
        Assert.Same(root.Children[9].Children[0], practiceNodes.Single(n => n.Path == "1.10.1").Node);

        var plan = root.ToPlanNode();
        var graphNodes = PlanGraph.Build(plan).Nodes;
        var planNodes = PlanTraversal.WithPaths(plan, n => n.Children).ToArray();
        Assert.Equal(graphNodes.Select(n => n.Path), practiceNodes.Select(n => n.Path));
        Assert.Equal(graphNodes.Select(n => (n.Node, n.Path)), planNodes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("1.0")]
    [InlineData("1.01")]
    [InlineData("1.1.1")]
    public void InvalidNodePathsDoNotRecordAnAttempt(string path)
    {
        var exercise = new PracticeExercise
        {
            Id = "node", Kind = "node", Answer = "1.1",
            Plan = new() { Children = [new() { NodeType = "Sort" }] }
        };
        var session = new PracticeSession(PracticeMode.Guided, [exercise]);
        Assert.Throws<ArgumentException>(() => session.Submit(exercise.Id, path));
        Assert.Null(session.First(exercise.Id));
        Assert.Null(session.Latest(exercise.Id));
        Assert.Equal(0, session.Answered);
        Assert.False(session.CanFinish);

        Assert.False(session.Submit(exercise.Id, "1").Correct);
        Assert.True(session.Submit(exercise.Id, "1.1").Correct);
        Assert.Equal(0, session.Score);
        Assert.True(session.CanFinish);
    }

    [Fact]
    public void CatalogContainsParseableSqlAndBothInteractionTypes()
    {
        var tasks = PracticeCatalog.Load();
        Assert.Equal(16, tasks.Count);
        Assert.Equal(5, tasks.Count(e => e.Kind == "node"));
        Assert.Contains(tasks, e => e.ComparisonPlan is not null);
        foreach (var e in tasks)
        {
            var parsed = new PostgreSqlQueryService().ParseSummary(e.Sql);
            Assert.True(parsed.IsSuccess, e.Id + ": " + parsed.ErrorMessage);
            Assert.Single(parsed.Statements);
        }
    }
    [Fact]
    public void CorrectNodeKeysMatchTheEvidence()
    {
        var tasks = PracticeCatalog.Load();
        var selected = tasks.Where(e => e.Kind == "node").ToDictionary(e => e.Id,
            e => PlanGraph.Build(e.Plan.ToPlanNode()).Nodes.Single(n => n.Path == e.Answer).Node);
        Assert.Equal("Seq Scan", selected["read-table"].NodeType);
        Assert.Equal("Disk", selected["sort-disk"].AdditionalProperties["Sort Space Type"].GetString());
        Assert.Equal(100, selected["estimate"].ActualRows / selected["estimate"].PlanRows);
        Assert.Equal("Bitmap Heap Scan", selected["bitmap"].NodeType);
        Assert.Equal(100, selected["repeat"].ActualLoops);
        Assert.Equal("order_items", selected["repeat"].RelationName);
    }
    [Fact]
    public void RetryDoesNotRewriteFirstAttemptOrInflateScore()
    {
        var session = new PracticeSession(PracticeMode.Guided);
        var q = session.Exercises.First(e => e.Kind == "choice");
        session.Submit(q.Id, q.Options.First(o => o.Id != q.Answer).Id);
        session.Submit(q.Id, q.Answer);
        Assert.Equal(1, session.Answered);
        Assert.Equal(0, session.Score);
        Assert.True(session.Latest(q.Id)!.Correct);
        Assert.False(session.First(q.Id)!.Correct);
        Assert.Contains(q.Explanation, session.Explanation(q.Id));
    }
    [Fact]
    public void HintsAreTrackedAndAreNotRetroactive()
    {
        var session = new PracticeSession(PracticeMode.Guided);
        var q = session.Exercises[0];
        Assert.Equal(q.Hint, session.RequestHint(q.Id));
        session.Submit(q.Id, q.Answer);
        Assert.Equal(1, session.Score);
        Assert.Equal(0, session.UnassistedScore);
        q = session.Exercises[1];
        session.Submit(q.Id, q.Answer);
        session.RequestHint(q.Id);
        Assert.Equal(1, session.UnassistedScore);
    }
    [Fact]
    public void TestModeDoesNotRevealFeedbackAndLocksSubmittedAnswer()
    {
        var session = new PracticeSession(PracticeMode.Test);
        var q = session.Exercises[0];
        Assert.Throws<InvalidOperationException>(() => session.RequestHint(q.Id));
        session.Submit(q.Id, q.Answer);
        Assert.DoesNotContain(q.Explanation, session.Explanation(q.Id));
        Assert.Throws<InvalidOperationException>(() => session.Submit(q.Id, q.Answer));
        Assert.Throws<InvalidOperationException>(() => session.Finish());
        foreach (var e in session.Exercises.Skip(1))
            session.Submit(e.Id, e.Answer);
        session.Finish();
        Assert.Equal(16, session.Score);
        Assert.True(session.IsFinished);
        Assert.Contains(q.Explanation, session.Explanation(q.Id));
        Assert.Throws<InvalidOperationException>(() => session.Submit(q.Id, q.Answer));
        Assert.Equal(16, session.Topics.Sum(t => t.Correct));
    }
    [Fact]
    public void InvalidOrMissingAnswerCannotAdvanceProgress()
    {
        var s = new PracticeSession(PracticeMode.Guided);
        Assert.Throws<ArgumentException>(() => s.Submit(s.Exercises[0].Id, ""));
        Assert.Throws<ArgumentException>(() => s.Submit("missing", "1"));
        Assert.Equal(0, s.Answered);
        Assert.False(s.CanFinish);
    }
    [Fact]
    public void SessionsAndPlanCopiesAreIndependent()
    {
        var a = new PracticeSession(PracticeMode.Guided);
        var b = new PracticeSession(PracticeMode.Test);
        var root = a.Exercises[0].Plan.ToPlanNode();
        root.Children.Clear();
        Assert.NotEmpty(a.Exercises[0].Plan.ToPlanNode().Children);
        a.Submit(a.Exercises[0].Id, a.Exercises[0].Answer);
        Assert.Equal(0, b.Answered);
        Assert.False(b.IsFinished);
    }
}
