using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Csak a kiválasztott SELECT bemeneti paramétereit köti SQL-konstansokhoz; rutint nem hív.</summary>
internal static class RoutineSelectPreparation
{
    internal static string ProjectionConflictReason(string sql, IReadOnlyList<string> names, string? parameterQualifier = null)
    {
        if (names.Count == 0 && parameterQualifier is null) return "";
        bool conflict = false;
        new PostgreSqlAstWalker().Walk(new PostgreSqlQueryParser().Parse(sql), 1, entry =>
        {
            if (entry.Node is Alias alias && (alias.Colnames.Any(n => names.Contains(n.String?.Sval)) || alias.Aliasname == parameterQualifier)) conflict = true;
            if (entry.Node is RangeVar { Alias: null } relation && relation.Relname == parameterQualifier) conflict = true;
            SelectStmt? select = entry.Node switch
            {
                RangeSubselect sub => sub.Subquery?.SelectStmt,
                CommonTableExpr cte => cte.Ctequery?.SelectStmt,
                _ => null
            };
            if (entry.Node is CommonTableExpr c && c.Aliascolnames.Any(n => names.Contains(n.String?.Sval))) conflict = true;
            if (select is null) return;
            foreach (var target in select.TargetList)
            {
                var res = target.ResTarget;
                string? output = res.Name.Length > 0 ? res.Name : OutputName(res.Val);
                if (output is not null && names.Contains(output)) conflict = true;
                if (output is null && names.Count > 0 && res.Val.ColumnRef is not { } column)
                    conflict = true; // A fel nem oldott származtatott kimeneti név elfedhet egy paramétert.
            }
        });
        return conflict ? "Egy paraméterhivatkozás oszlopnévvel vagy táblanévvel is összekeverhető. Használj egyértelmű paraméterhivatkozást és eltérő táblanevet vagy aliast." : "";

        static string? OutputName(Node node) => node.TypeCast is { } cast ? OutputName(cast.Arg) :
            node.ColumnRef?.Fields.LastOrDefault()?.String?.Sval ?? node.FuncCall?.Funcname.LastOrDefault()?.String?.Sval ??
            (node.AConst is not null ? "?column?" : node.CoalesceExpr is not null ? "coalesce" : null);
    }

    internal static bool TryReadType(string sqlType, out PgSqlParser.TypeName type)
    {
        type = null!;
        try
        {
            var parsed = new PostgreSqlQueryParser().Parse("SELECT NULL::" + sqlType);
            var select = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.SelectStmt : null;
            var cast = select?.TargetList.Count == 1 ? select.TargetList[0].ResTarget.Val.TypeCast : null;
            if (cast is null || select!.FromClause.Count > 0 || select.WhereClause is not null || select.SortClause.Count > 0 ||
                select.LimitCount is not null || cast.TypeName.ArrayBounds.Count > 0) return false;
            var names = cast.TypeName.Names.Select(n => n.String?.Sval).ToArray();
            if (names.Length is not (1 or 2) || names.Length == 2 && names[0] != "pg_catalog") return false;
            if (names[^1] is not ("int2" or "int4" or "int8" or "numeric" or "float4" or "float8" or "text" or "varchar" or "bpchar" or "bool" or "date" or "timestamp" or "timestamptz" or "uuid")) return false;
            type = cast.TypeName.Clone();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { return false; }
    }

    internal static IReadOnlyList<Node> ReadValues(IReadOnlyList<RoutineInputParameter> parameters, IReadOnlyList<string> values)
    {
        if (values.Count != parameters.Count) throw new ArgumentException("Minden bemeneti paraméterhez adj meg tesztértéket.");
        var result = new List<Node>();
        for (int i = 0; i < parameters.Count; i++)
        {
            if (!TryReadType(parameters[i].SqlType, out var type))
                throw new ArgumentException($"A(z) {parameters[i].Name} paraméter típusa még nem használható önálló SELECT-méréshez.");
            if (string.IsNullOrWhiteSpace(values[i])) throw new ArgumentException($"Add meg a(z) {parameters[i].Name} paraméter értékét.");
            var parsed = new PostgreSqlQueryParser().Parse("SELECT " + values[i]);
            var select = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.SelectStmt : null;
            if (select is null || select.TargetList.Count != 1 || select.TargetList[0].ResTarget.Name.Length != 0 ||
                select.TargetList[0].ResTarget.Val.AConst is null || select.FromClause.Count != 0 || select.WhereClause is not null ||
                select.SortClause.Count != 0 || select.GroupClause.Count != 0 || select.HavingClause is not null || select.LimitCount is not null ||
                select.LimitOffset is not null || select.WithClause is not null || select.IntoClause is not null || select.LockingClause.Count != 0 ||
                select.DistinctClause.Count != 0 || select.Op != SetOperation.SetopNone)
                throw new ArgumentException("Tesztértékként egyetlen szám, idézőjeles szöveg vagy dátum, logikai érték vagy NULL adható meg.");
            result.Add(new() { TypeCast = new() { Arg = select.TargetList[0].ResTarget.Val.Clone(), TypeName = type } });
        }
        return result;
    }

    internal static string Bind(string sql, IReadOnlyDictionary<int, int> bindings, IReadOnlyList<Node> values)
    {
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        var nodes = new List<Node>();
        new PostgreSqlAstWalker().Walk(parsed, 1, entry => { if (entry.Node is Node node) nodes.Add(node); });
        foreach (var node in nodes)
        {
            if (node.ParamRef is not { } parameter) continue;
            if (!bindings.TryGetValue(parameter.Number, out int index) || index < 0 || index >= values.Count)
                throw new InvalidOperationException("A SELECT helyi változót vagy futás közben keletkező értéket használ; önállóan nem mérhető.");
            node.TypeCast = values[index].TypeCast.Clone();
        }
        string result = RoutineSqlPreparation.Deparse(parsed);
        new ExplainQueryValidator().Validate(result);
        return result;
    }

    internal static string BindingBlockReason(string sql, IReadOnlyDictionary<int, int> bindings, IReadOnlyList<RoutineInputParameter> parameters)
    {
        string reason = "";
        new PostgreSqlAstWalker().Walk(new PostgreSqlQueryParser().Parse(sql), 1, entry =>
        {
            if (entry.Node is not ParamRef p) return;
            if (!bindings.TryGetValue(p.Number, out int index))
                reason = "A SELECT helyi változót, rekordmezőt vagy módosítható paramétert használ. Az értéke csak a rutin futása közben derül ki.";
            else if (!TryReadType(parameters[index].SqlType, out _))
                reason = $"A(z) {parameters[index].Name} paraméter típusa még nem támogatott az önálló méréshez.";
        });
        return reason;
    }
}
