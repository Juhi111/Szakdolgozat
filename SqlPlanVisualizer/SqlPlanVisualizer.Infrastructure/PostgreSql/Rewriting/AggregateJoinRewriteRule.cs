using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Az összesítő hívás változatlan marad: nincs SUM(SUM), eltérő kimeneti típus vagy lebegőpontos újracsoportosítás.</summary>
public abstract class AggregateJoinRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    public override RewriteOutput Output => RewriteOutput.Alternative;
    /// <summary>Csak változatlanul áthelyezhető COUNT és pontos numerikus összesítő hívásokat enged.</summary>
    protected static bool Aggregate(Node? node, RangeVar relation, DatabaseTableMetadata table)
    {
        if (node?.FuncCall is not { Over: null, AggFilter: null, AggDistinct: false, AggOrder.Count: 0, AggWithinGroup: false, FuncVariadic: false } f)
            return false;
        if (RewriteAst.GetFunctionName(f) == "count" && f.AggStar && f.Args.Count == 0) return true;
        return RewriteAst.GetFunctionName(f) is "count" or "sum" or "avg" or "min" or "max" && f.Args.Count == 1 &&
            Column(f.Args[0], relation, table, false) is { TypeSchema: "pg_catalog", IsDomain: false, TypeName: "int2" or "int4" or "int8" or "numeric" };
    }
    protected static Node Target(Node value, string name) => new() { ResTarget = new ResTarget { Val = value, Name = name } };
    /// <summary>A csoportosított SELECT-et aliasszal ellátott FROM-alkérdéssé csomagolja.</summary>
    protected static Node Derived(SelectStmt query, string alias) => new()
    {
        RangeSubselect = new RangeSubselect
        { Subquery = new Node { SelectStmt = query }, Alias = new Alias { Aliasname = alias } }
    };
    /// <summary>A technikai táblanévhez a meglévő aliasokkal és táblanevekkel nem ütköző változatot választ.</summary>
    protected static string FreshAlias(SelectStmt select)
    {
        var names = select.Descendants<Alias>().Select(a => a.Aliasname)
            .Concat(select.Descendants<RangeVar>().Select(r => r.Relname)).ToHashSet(StringComparer.Ordinal);
        string name = "__spv_aggregate";
        for (int i = 1; names.Contains(name); i++) name = "__spv_aggregate_" + i;
        return name;
    }
    /// <summary>A külső tábla kulcsait a csoportosított alkérdés technikai kulcsoszlopaihoz kapcsolja.</summary>
    protected static Node GroupJoin(RangeVar parent, IReadOnlyList<(string Left, string Right)> pairs, string alias)
    {
        var conditions = pairs.Select((pair, i) => PgAst.Op("=", QualifiedColumn(parent, pair.Left),
            PgAst.Column(alias, "__key_" + i).AsNode()).AsNode()).ToArray();
        return conditions.Length == 1 ? conditions[0] : PgAst.And(conditions).AsNode();
    }
    /// <summary>A gyermek tábla kapcsolási kulcsaiból építi fel az új csoportosított alkérdés alapját.</summary>
    protected static SelectStmt Grouped(RangeVar child, IReadOnlyList<(string Left, string Right)> pairs)
    {
        var q = new SelectStmt();
        q.FromClause.Add(new Node { RangeVar = child.Clone() });
        for (int i = 0; i < pairs.Count; i++)
        {
            var column = QualifiedColumn(child, pairs[i].Right);
            q.TargetList.Add(Target(column, "__key_" + i));
            q.GroupClause.Add(column.Clone());
        }
        return q;
    }
}
