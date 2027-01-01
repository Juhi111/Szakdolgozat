using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

/// <summary>A közvetlen FROM-táblák feltételágankénti összekötöttségét vizsgálja.</summary>
public class PossibleCartesianProductCollector : CollectorBase<SelectStmt>
{

    /// <summary>A feltétel egyik lehetséges ágában szétváló táblacsoportokat adja tovább a figyelmeztetéshez.</summary>
    protected override void CollectNode(SelectStmt select, NodeVisit context, SqlStatementSummary summary)
    {
        if (select.Op != SetOperation.SetopNone || select.FromClause.Count < 2 || select.HavingClause is not null ||
            select.FromClause.Any(item => item.RangeVar is null))
            return;

        var tables = select.FromClause.Select(item => item.RangeVar).ToArray();
        var alternatives = select.WhereClause is null ? new List<int[]> { Separate(tables.Length) } : Connections(select.WhereClause, tables, 0);
        var groups = alternatives?.FirstOrDefault(group => group.Distinct().Count() > 1);
        if (groups is null)
            return;

        var relations = tables.Select(DisplayName).ToList();
        summary.PossibleCartesianProducts.Add(new PossibleCartesianProductOccurrence
        {
            Relations = relations,
            DisconnectedGroups = Enumerable.Range(0, tables.Length).GroupBy(i => groups[i])
                .Select(group => group.Select(i => relations[i]).ToList()).ToList(),
            SourceOffset = tables.FirstOrDefault(table => table.Location >= 0)?.Location
        });
    }

    // Csak az adott SELECT közvetlen, egyértelműen minősített oszlopait vizsgáljuk.
    // Ismeretlen kifejezésnél nem állítjuk, hogy hiányzik a kapcsolat.
    private static List<int[]>? Connections(Node node, RangeVar[] tables, int depth)
    {
        if (depth > 64)
            return null;
        if (node.BoolExpr is { } boolean)
        {
            if (boolean.Boolop is not (BoolExprType.AndExpr or BoolExprType.OrExpr) || boolean.Args.Count == 0)
                return null;
            var result = boolean.Boolop == BoolExprType.AndExpr ? new List<int[]> { Separate(tables.Length) } : new List<int[]>();
            foreach (var argument in boolean.Args)
            {
                var next = Connections(argument, tables, depth + 1);
                if (next is null)
                    return null;
                var combined = boolean.Boolop == BoolExprType.AndExpr
                    ? result.SelectMany(first => next.Select(second => Merge(first, second)))
                    : result.Concat(next);
                // A feltételágakat külön tartjuk: egy későbbi AND különböző úton is összekötheti őket.
                // Nagy logikai kifejezésnél nem végzünk korlátlan kombinációkeresést.
                result = combined.DistinctBy(group => string.Join(",", group)).Take(65).ToList();
                if (result.Count > 64)
                    return null;
            }
            return result;
        }

        var groups = Separate(tables.Length);
        if (node.AConst is { Isnull: true } || node.AConst?.Boolval?.Boolval == false)
            return new();
        if (node.AConst?.Boolval?.Boolval == true || node.ColumnRef is { } column && Resolve(column, tables) >= 0 ||
            node.NullTest?.Arg?.ColumnRef is { } nullColumn && Resolve(nullColumn, tables) >= 0)
            return new() { groups };
        if (node.AExpr is not { Kind: A_Expr_Kind.AexprOp } comparison || comparison.Name.Count != 1 ||
            comparison.Name[0].String?.Sval is not ("=" or "<>" or "!=" or "<" or "<=" or ">" or ">=") ||
            !TryOperand(comparison.Lexpr, tables, out int left) || !TryOperand(comparison.Rexpr, tables, out int right) ||
            left < 0 && right < 0)
            return null;
        if (left >= 0 && right >= 0)
            Join(groups, left, right);
        return new() { groups };
    }

    /// <summary>Oszlophoz táblaszámot ad, konstanshoz -1-et; ismeretlen kifejezést elutasít.</summary>
    private static bool TryOperand(Node? node, RangeVar[] tables, out int relation)
    {
        relation = -1;
        if (node?.ColumnRef is { } column)
            return (relation = Resolve(column, tables)) >= 0;
        return node?.AConst is { Isnull: false };
    }

    /// <summary>Az alias/séma/tábla alapján egyetlen FROM-elemhez rendel oszlopot; kétértelműség esetén -1-et ad.</summary>
    private static int Resolve(ColumnRef column, RangeVar[] tables)
    {
        if (column.Fields.Count is < 2 or > 4 || column.Fields.Any(field => field.String is null))
            return -1;
        var qualifier = column.Fields.Take(column.Fields.Count - 1).Select(field => field.String.Sval).ToArray();
        int found = -1;
        for (int i = 0; i < tables.Length; i++)
        {
            var table = tables[i];
            bool matches = table.Alias is { } alias ? qualifier.Length == 1 && qualifier[0] == alias.Aliasname :
                qualifier.Length == 1 && qualifier[0] == table.Relname ||
                qualifier.Length == 2 && qualifier[0] == table.Schemaname && qualifier[1] == table.Relname ||
                qualifier.Length == 3 && qualifier[0] == table.Catalogname && qualifier[1] == table.Schemaname && qualifier[2] == table.Relname;
            if (!matches)
                continue;
            if (found >= 0)
                return -1;
            found = i;
        }
        return found;
    }

    private static int[] Separate(int count) => Enumerable.Range(0, count).ToArray();

    /// <summary>Két AND-tag összekötéseit egyesíti, az eredeti ágak tömbjeinek módosítása nélkül.</summary>
    private static int[] Merge(int[] first, int[] second)
    {
        var result = (int[])first.Clone();
        for (int i = 0; i < second.Length; i++)
            Join(result, i, Array.IndexOf(second, second[i]));
        return result;
    }

    /// <summary>A két táblacsoport azonosítóját a kisebbikre cseréli, így a csoportkiosztás összehasonlítható.</summary>
    private static void Join(int[] groups, int left, int right)
    {
        int oldGroup = Math.Max(groups[right], groups[left]), newGroup = Math.Min(groups[right], groups[left]);
        for (int i = 0; i < groups.Length; i++)
            if (groups[i] == oldGroup)
                groups[i] = newGroup;
    }

    /// <summary>Az érintett fizikai táblát és esetleges aliasát állítja össze a figyelmeztetéshez.</summary>
    private static string DisplayName(RangeVar table)
    {
        string name = string.IsNullOrEmpty(table.Schemaname) ? table.Relname : $"{table.Schemaname}.{table.Relname}";
        if (!string.IsNullOrEmpty(table.Catalogname))
            name = $"{table.Catalogname}.{name}";
        return table.Alias is { Aliasname.Length: > 0 } alias ? $"{name} AS {alias.Aliasname}" : name;
    }
}
