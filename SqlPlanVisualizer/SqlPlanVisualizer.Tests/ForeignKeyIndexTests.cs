using System.Text.Json;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;
namespace SqlPlanVisualizer.Tests;

public class ForeignKeyIndexTests
{
    private static DatabaseTableMetadata Table(List<DatabaseIndexMetadata>? indexes = null) => new()
    {
        Schema = "lab",
        Table = "orders",
        RelationKind = "r",
        HasDescendants = false,
        Keys = [new() { Name = "fk_customer", Kind = "f", Columns = ["tenant", "customer"] }],
        Indexes = indexes ?? []
    };
    private static DatabaseIndexMetadata Index(string[] columns, string? predicate = null, bool valid = true, bool included = false) => new()
    {
        Method = "btree",
        IsLive = true,
        IsReady = true,
        IsValid = valid,
        HasDefaultOperatorClasses = true,
        Predicate = predicate,
        Elements = columns.Select((c, p) => new DatabaseIndexElement { Column = c, Definition = c, Position = p + 1, Included = included }).ToList()
    };
    [Theory]
    [InlineData("tenant,customer", false)]
    [InlineData("customer,tenant,other", false)]
    [InlineData("other,tenant,customer", true)]
    [InlineData("customer", true)]
    [InlineData("tenant,tenant", true)]
    public void ExistingIndex_MustCoverAllFkColumnsInLeadingKeys(string columns, bool warn)
        => Assert.Equal(warn, ForeignKeyIndexAnalysis.Evaluate(Table([Index(columns.Split(','))]), new()).Any());

    [Fact]
    public void PartialInvalidAndIncludedOnlyIndexes_AreNotDeclaredFullSupport()
    {
        foreach (var index in new[] { Index(["tenant", "customer"], "active"), Index(["tenant", "customer"], valid: false), Index(["tenant", "customer"], included: true) })
            Assert.Single(ForeignKeyIndexAnalysis.Evaluate(Table([index]), new()));
    }

    [Fact]
    public void UnknownTableScope_IsSkipped()
    {
        Assert.Empty(ForeignKeyIndexAnalysis.Evaluate(new()
        {
            Keys = Table().Keys
        }, new()));
        Assert.Empty(ForeignKeyIndexAnalysis.Evaluate(new()
        {
            RelationKind = "p",
            HasDescendants = false,
            Keys = Table().Keys
        }, new()));
    }

    [Fact]
    public void DdlIsQuotedAndSavedAsAdvisoryEvidence()
    {
        var table = new DatabaseTableMetadata
        {
            Schema = "odd\"schema",
            Table = "order",
            RelationKind = "r",
            HasDescendants = false,
            Keys = [new() { Kind = "f", Columns = ["customer\"id"] }]
        };
        var item = Assert.Single(ForeignKeyIndexAnalysis.Evaluate(table, new()));
        Assert.Equal("CREATE INDEX ON \"odd\"\"schema\".\"order\" (\"customer\"\"id\");", item.SuggestedSql);
        var snapshot = IndexAssessmentSnapshot.Capture(new(DateTimeOffset.UtcNow, "test", [new(table, [item])], []));
        var copy = JsonSerializer.Deserialize<IndexAssessmentSnapshot>(JsonSerializer.Serialize(snapshot))!;
        Assert.Equal(item.SuggestedSql, Assert.Single(copy.Items).SuggestedSql);
        Assert.Equal("FOREIGN_KEY_INDEX_CANDIDATE", copy.Items[0].RuleId);
        Assert.NotEmpty(copy.Items[0].Assessment!.Evidence);
    }
}
