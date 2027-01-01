using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A teljes elsődleges kulcs mellől hagyja el a fölösleges csoportosító oszlopokat.</summary>
public sealed class RedundantGroupByRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    public const string Id = "REDUNDANT_GROUP_BY_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Csoportosítás a teljes elsődleges kulccsal";
    protected override string Explanation => "A teljes elsődleges kulcs egyetlen táblasort azonosít. Az ugyanebből a táblából származó további csoportosító oszlopok ezért elhagyhatók; az oszlopok a kimenetben megmaradnak.";
    protected override bool Supports(SelectStmt s) => RewriteAst.IsSimpleSingleTableSelect(s) && s.WithClause is null && s.GroupClause.Count > 1;
    /// <summary>A csoportosításból a teljes elsődleges kulcsot tartja meg; a SELECT oszlopait nem törli.</summary>
    protected override bool Rewrite(SelectStmt s)
    {
        var relation = s.FromClause[0].RangeVar;
        if (Table(relation) is not { } table || s.GroupClause.Any(n => Column(n, relation, table) is null)) return false;
        if (RewriteAst.Contains(s, n => n is GroupingFunc)) return false;
        var proof = new SelectStmt();
        proof.TargetList.Add(s.GroupClause.Select(n => new Node { ResTarget = new ResTarget { Val = n.Clone() } }));
        if (!UniqueProjection(proof, relation, table)) return false;
        var key = table.Keys.Single(k => k.Kind == "p");
        var remove = s.GroupClause.Where(n => !key.Columns.Contains(Column(n, relation, table)!.Name)).ToArray();
        foreach (var column in remove) s.GroupClause.Remove(column);
        return remove.Length > 0;
    }
}
