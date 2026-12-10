using System.Text.Json;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az önálló SELECT-mérésből hiányzó eljárásállapotot felismeri, de nem próbálja előállítani.</summary>
internal sealed class RoutineSelectContext
{
    private readonly HashSet<string> _changedParameters = new(StringComparer.Ordinal);
    private readonly HashSet<string> _writtenRelations = new(StringComparer.Ordinal);
    private string _unknownState = "";

    internal static RoutineSelectContext FromPlpgsql(PlpgsqlRoutineDocument document, IReadOnlyList<RoutineInputParameter> parameters)
    {
        var result = new RoutineSelectContext();
        foreach (var group in document.Variables.GroupBy(v => v.Name).Where(g => g.Count() > 1))
            result._changedParameters.Add(group.Key);
        using var native = JsonDocument.Parse(document.NativeTreeJson);
        var function = native.RootElement[0].GetProperty("PLpgSQL_function");
        var names = new List<string>();
        if (function.TryGetProperty("datums", out var datums))
            foreach (var datum in datums.EnumerateArray())
                names.Add(datum.EnumerateObject().Select(p => p.Value.TryGetProperty("refname", out var name) ? name.GetString() ?? "" : "").FirstOrDefault() ?? "");
        foreach (var property in function.EnumerateObject().Where(p => p.Name != "datums")) Visit(property.Value);
        foreach (var expression in document.Expressions)
        {
            if (expression.Context.Contains("dyn", StringComparison.Ordinal)) continue;
            if (expression.Context == "PLpgSQL_stmt_assign")
            {
                var tokens = PlpgsqlNativeParser.Scan(expression.Sql);
                int assignment = tokens.ToList().FindIndex(t => t.Text is ":=" or "=");
                if (assignment > 0)
                {
                    // A libpg_query elhagyja a nulla értékű varno mezőt; ilyenkor az elemző által azonosított értékadási célt használjuk.
                    string targetSql = "SELECT " + expression.Sql[..tokens[assignment].Start];
                    try
                    {
                        var target = new PostgreSqlQueryParser().Parse(targetSql).Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val.ColumnRef;
                        if (target is not null)
                            foreach (var part in target.Fields.Where(p => p.String is not null)) result._changedParameters.Add(part.String.Sval);
                    }
                    catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
                    { result._unknownState = "A rutin egyik változóértékadásának célja nem állapítható meg; a SELECT önálló mérése kimarad."; }
                    result.ReadStatement("SELECT " + expression.Sql[tokens[assignment].End..], false);
                    continue;
                }
            }
            string sql = expression.ParseMode == 0 ? expression.Sql : "SELECT " + expression.Sql;
            result.ReadStatement(sql, expression.ParseMode == 0);
        }
        if (document.Statements.Any(s => s.Contains("dyn", StringComparison.Ordinal)))
            result._unknownState = "A rutin dinamikus SQL-t használ, amelynek előkészített adatai és mellékhatásai nem ismertek. Ezt a SELECT-et önállóan nem mérjük.";
        return result;

        void Visit(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Array) { foreach (var child in element.EnumerateArray()) Visit(child); return; }
            if (element.ValueKind != JsonValueKind.Object) return;
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name == "varno" && property.Value.TryGetInt32(out int id) && id >= 0 && id < names.Count)
                    result._changedParameters.Add(names[id]);
                // A FOR/FOREACH és SELECT INTO céljai datum objektumként is megjelenhetnek a szerializált fában.
                if (property.Name == "refname" && property.Value.ValueKind == JsonValueKind.String)
                    result._changedParameters.Add(property.Value.GetString()!);
                if (property.Name == "name" && property.Value.ValueKind == JsonValueKind.String)
                    result._changedParameters.Add(property.Value.GetString()!);
                if (property.Name == "PLpgSQL_diag_item")
                {
                    int target = property.Value.TryGetProperty("target", out var number) ? number.GetInt32() : 0;
                    if (target >= 0 && target < names.Count) result._changedParameters.Add(names[target]);
                }
                if (property.Name is "PLpgSQL_stmt_call" or "PLpgSQL_stmt_commit" or "PLpgSQL_stmt_rollback")
                    result._unknownState = "A SELECT a rutin közben előálló adatállapottól függhet; ezt a részt nem futtatjuk önállóan.";
                Visit(property.Value);
            }
        }
    }

    internal static RoutineSelectContext FromSql(ParseResult statements)
    {
        var result = new RoutineSelectContext();
        foreach (var statement in statements.Stmts)
        {
            var parsed = new ParseResult(); parsed.Stmts.Add(statement.Clone());
            result.ReadStatement(RoutineSqlPreparation.Deparse(parsed), true);
        }
        return result;
    }

    private void ReadStatement(string sql, bool statement)
    {
        try
        {
            var parsed = new PostgreSqlQueryParser().Parse(sql);
            new PostgreSqlAstWalker().Walk(parsed, 1, entry =>
            {
                RangeVar? target = entry.Node switch
                {
                    InsertStmt insert => insert.Relation,
                    UpdateStmt update => update.Relation,
                    DeleteStmt delete => delete.Relation,
                    _ => null
                };
                if (target is not null) _writtenRelations.Add(target.Relname);
                if (entry.Node is FuncCall call)
                {
                    // A rutin más részén álló önálló kifejezés írást vagy külső műveletet is rejthet.
                    try { RoutineSelectSafetyGuard.ValidateSyntax("SELECT " + FunctionSql(call)); }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                    { _unknownState = "A rutin egy másik kifejezése ismeretlen mellékhatású függvényt hívhat. A függő SELECT-et nem futtatjuk önállóan."; }
                }
            });
            if (statement && parsed.Stmts.Any(s => s.Stmt.SelectStmt is null && s.Stmt.InsertStmt is null && s.Stmt.UpdateStmt is null && s.Stmt.DeleteStmt is null))
                _unknownState = "A rutin ideiglenes táblát vagy más előkészített adatállapotot kezelhet. A függő SELECT-et nem futtatjuk önállóan.";
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            if (statement) _unknownState = "A rutin egyik SQL-részének adatfüggősége nem állapítható meg. A függő SELECT önálló mérése kimarad.";
        }
    }

    private static string FunctionSql(FuncCall function)
    {
        var parsed = new PostgreSqlQueryParser().Parse("SELECT 1");
        parsed.Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val.FuncCall = function.Clone();
        return RoutineSqlPreparation.Deparse(parsed)[7..].Trim().TrimEnd(';');
    }

    internal string BlockReason(string sql, IReadOnlyDictionary<int, int> bindings, IReadOnlyList<RoutineInputParameter> parameters)
    {
        foreach (var index in bindings.Values)
            if (_changedParameters.Contains(parameters[index].Name))
                return $"A(z) {parameters[index].Name} paramétert a rutin módosítja vagy helyi változó takarja el; a SELECT futáskori értékét nem ismerjük.";
        var relations = new List<RangeVar>();
        new PostgreSqlAstWalker().Walk(new PostgreSqlQueryParser().Parse(sql), 1, entry => { if (entry.Node is RangeVar relation) relations.Add(relation); });
        if (_unknownState.Length > 0) return _unknownState;
        if (relations.Any(r => _writtenRelations.Contains(r.Relname)))
            return "A SELECT olyan táblából olvas, amelyet a rutin is módosít. Az önálló méréshez hiányozna a rutin közben kialakuló adatállapot.";
        return "";
    }
}
