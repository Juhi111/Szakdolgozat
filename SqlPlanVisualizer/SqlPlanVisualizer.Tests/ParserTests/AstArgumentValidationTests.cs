using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;
using Xunit;

namespace SqlPlanVisualizer.Tests.ParserTests;

public sealed class AstArgumentValidationTests
{
    [Fact]
    public void ColumnReaderRejectsMissingColumnWithItsParameterName()
    {
        var error = Assert.Throws<ArgumentNullException>(() => AstColumnReferenceReader.TryRead(null!, out _, out _));
        Assert.Equal("column", error.ParamName);
    }

    [Fact]
    public void PathFormatterRejectsMissingContextRatherThanReturningAnEmptyPath()
    {
        var error = Assert.Throws<ArgumentNullException>(() => new AstPathFormatter().Format(null!));
        Assert.Equal("context", error.ParamName);
    }

    [Fact]
    public void CollectorRejectsMissingEntryBeforeReadingItsNode()
    {
        var error = Assert.Throws<ArgumentNullException>(() => new WildcardProjectionCollector().Collect(null!, new SqlStatementSummary()));
        Assert.Equal("entry", error.ParamName);
    }

    [Fact]
    public void CollectorRejectsMissingSummaryEvenForAnUnrelatedNode()
    {
        var entry = new AstVisitEntry(new SelectStmt(), new AstVisitContext(1));
        var error = Assert.Throws<ArgumentNullException>(() => new WildcardProjectionCollector().Collect(entry, null!));
        Assert.Equal("summary", error.ParamName);
    }
}
