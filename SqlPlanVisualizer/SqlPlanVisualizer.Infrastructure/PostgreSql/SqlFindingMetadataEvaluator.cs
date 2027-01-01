using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Csak az egyértelműen feloldott oszlop adatait kapcsolja az adott SQL-előforduláshoz.</summary>
internal static class SqlFindingMetadataEvaluator
{
    /// <summary>A konkrét SQL-előforduláshoz rendel feloldott típus-, kulcs- és NULL-adatot, megőrizve a forráspozícióját.</summary>
    public static IReadOnlyList<IndexObservation> Evaluate(DatabaseTableMetadata table, CombinedAnalysisResult result)
    {
        if (result.Pair.Plan.Origin?.SqlText is not { Length: > 0 } sql) return [];
        ParseResult document;
        try { document = RewriteAst.Parse(sql); }
        catch (FormatException) { return []; }
        return Evaluate(table, result, document);
    }

    /// <summary>A konkrét SQL-előforduláshoz rendel feloldott típus-, kulcs- és NULL-adatot, megőrizve a forráspozícióját.</summary>
    internal static IReadOnlyList<IndexObservation> Evaluate(DatabaseTableMetadata table, CombinedAnalysisResult result, ParseResult? document)
    {
        var observations = new List<IndexObservation>();
        var select = document?.Stmts.Count == 1 ? document.Stmts[0].Stmt.SelectStmt : null;
        if (!DirectScope(select)) return observations;
        var relation = select!.FromClause[0].RangeVar;

        void Add(string rule, int offset, string title, string description)
        {
            if (offset >= 0 && result.SqlFindings.Any(f => f.RuleId == rule && f.SourceOffset == offset))
                observations.Add(new(title, description) { RelatedSqlRuleId = rule, SqlSourceOffset = offset });
        }

        if (MatchesSource(relation, table) && select.DistinctClause.Count == 1 && select.DistinctClause[0].NodeCase == Node.NodeOneofCase.None &&
            select.TargetList.Count > 0 && table.RelationKind == "r" && table.HasDescendants == false)
        {
            var selected = select.TargetList.Select(t => ColumnName(t.ResTarget?.Val, relation, table)).ToArray();
            if (selected.All(c => c is not null))
                foreach (var key in table.Keys.Where(k => k.Kind is "p" or "u" && k.Validated && !k.Deferrable &&
                    k.Columns.Count > 0 && k.Columns.All(c => selected.Contains(c))))
                    Add("DISTINCT_USAGE", select.TargetList[0].ResTarget.Location, "A kimenetben szereplő teljes kulcs",
                        $"A kijelölt oszlopok tartalmazzák a(z) {key.Name} teljes {(key.Kind == "p" ? "elsődleges" : "egyedi")} kulcsot ({string.Join(", ", key.Columns)}). " +
                        "Ez segíti az egyediség vizsgálatát. A DISTINCT elhagyhatóságát a külön átírási szabály ellenőrzi.");
        }

        if (MatchesSource(relation, table) && !RewriteAst.Contains(select, n => n is SubLink or RangeSubselect))
            foreach (var division in select.Descendants<A_Expr>().Where(IntegerDivisionPattern.Matches))
            {
                // Allekérdés és más lekérdezési szint oszlopaihoz nem használjuk a külső tábla típusait.
                bool? IntegerType(Node node)
                {
                    if (IntegerDivisionPattern.IsInteger(node)) return true;
                    string? name = ColumnName(node, relation, table);
                    var column = table.Columns.FirstOrDefault(c => c.Name == name);
                    if (column is not { TypeSchema: "pg_catalog", IsDomain: false }) return null;
                    return column.TypeName switch { "int2" or "int4" or "int8" => true, "numeric" or "float4" or "float8" => false, _ => null };
                }
                bool? a = IntegerType(division.Lexpr), b = IntegerType(division.Rexpr);
                if (a is null || b is null) continue;
                Add("INTEGER_DIVISION", division.Location, "Az osztás ellenőrzött típusai",
                    a == true && b == true ? "A feloldott oszloptípusok és literálok alapján mindkét operandus egész típusú: az osztás elhagyja a törtrészt." :
                    "A feloldott típusok között numeric vagy lebegőpontos operandus van: ennél az osztásnál nincs két egész operandus miatti csonkolás.");
            }

        if (select.WhereClause is null) return observations;
        var resolver = new AstContextResolver();
        foreach (var entry in (new RawStmt { Stmt = select.AsNode() }).Walk())
        {
            if (entry.Node is not BoolExpr { Boolop: BoolExprType.NotExpr, Args.Count: 1 } boolean ||
                !ReferenceEquals(resolver.FindSelectContext(entry), select) ||
                boolean.Args[0].SubLink is not { SubLinkType: SubLinkType.AnySublink, OperName.Count: 0 } link ||
                link.Subselect?.SelectStmt is not { } inner || !DirectScope(inner) || inner.TargetList.Count != 1)
                continue;
            int offset = boolean.Location >= 0 ? boolean.Location : link.Location;
            AddColumn(link.Testexpr, relation, "Külső érték", offset);
            AddColumn(inner.TargetList[0].ResTarget?.Val, inner.FromClause[0].RangeVar, "Az allekérdezés értéke", offset);
        }
        return observations;

        void AddColumn(Node? expression, RangeVar source, string side, int offset)
        {
            if (!MatchesSource(source, table) || ColumnName(expression, source, table) is not string name ||
                table.Columns.FirstOrDefault(c => c.Name == name) is not { } column) return;
            string nullable = column.IsNullable switch
            {
                false => "Az oszlopon a NULL tiltott.",
                true => "Az oszlop megenged NULL-t; a lekérdezés szűrése ezt kizárhatja. Ez nem bizonyítja, hogy az eredményben ténylegesen van NULL.",
                _ => "Az oszlop NULL-t megengedő vagy tiltó tulajdonságát nem sikerült megállapítani."
            };
            Add("NOT_IN_SUBQUERY", offset, "A NOT IN érintett oszlopának adatai", $"{side}: {table.DisplayName}.{name}. {nullable}");
        }
    }

    /// <summary>A táblanevet a tényleges sémafeloldással veti össze; azonos nevű másik táblához nem használ metaadatot.</summary>
    internal static bool MatchesSource(RangeVar relation, DatabaseTableMetadata table) =>
        string.IsNullOrEmpty(relation.Catalogname) && relation.Alias?.Colnames.Count is not > 0 && relation.Relname == table.Table &&
        (string.IsNullOrEmpty(relation.Schemaname)
            ? table.ResolvedReferences.Contains(new DatabaseTableReference(null, relation.Relname))
            : relation.Schemaname == table.Schema);

    private static bool DirectScope(SelectStmt? select) => RewriteAst.IsSimpleSingleTableSelect(select) && select!.WithClause is null &&
        select.FromClause[0].RangeVar.Alias?.Colnames.Count is not > 0;

    /// <summary>Csak az adott táblához vagy aliasához egyértelműen tartozó közvetlen oszlop nevét adja vissza.</summary>
    private static string? ColumnName(Node? expression, RangeVar relation, DatabaseTableMetadata table)
    {
        if (expression?.ColumnRef is not { } column || column.Fields.Any(f => f.String is null)) return null;
        bool matches = column.Fields.Count == 1 ||
            column.Fields.Count == 2 && column.Fields[0].String.Sval == (relation.Alias?.Aliasname ?? relation.Relname) ||
            column.Fields.Count == 3 && relation.Alias is null && column.Fields[0].String.Sval == table.Schema && column.Fields[1].String.Sval == relation.Relname;
        return matches ? column.Fields.Last().String.Sval : null;
    }
}
