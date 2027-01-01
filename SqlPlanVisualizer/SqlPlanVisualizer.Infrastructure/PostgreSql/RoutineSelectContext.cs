using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az önálló SELECT-mérésből hiányzó eljárásállapotot felismeri, de nem próbálja előállítani.</summary>
internal sealed class RoutineSelectContext
{
    private readonly HashSet<string> _changedParameters = new(StringComparer.Ordinal);
    private readonly HashSet<string> _writtenRelations = new(StringComparer.Ordinal);
    private string _unknownState = "";

    /// <summary>Összegyűjti a módosított vagy elfedett paramétereket, az írt táblákat és a nem követhető rutinállapotot.</summary>
    internal static RoutineSelectContext FromPlpgsql(PlpgsqlRoutineDocument document)
    {
        var result = new RoutineSelectContext();
        foreach (var group in document.VariableNames.GroupBy(name => name).Where(g => g.Count() > 1))
            result._changedParameters.Add(group.Key);
        var function = document.Function;
        // A parser kihagyhat ismeretlen datumokat (például triggeradatokat); ilyenkor az indexeket nem szabad eltolni.
        if (function.Root.Json.TryGetProperty("datums", out var datums) && datums.GetArrayLength() != function.Datums.Count)
            result._unknownState = "A rutin egyes változóinak azonosítója nem oldható fel; a SELECT önálló mérése kimarad.";
        else if (function.Body is { } body)
            foreach (var node in body.Descendants().Prepend(body))
            {
                if (node.Json.TryGetProperty("varno", out var number)) AddDatum(number.GetInt32());
                // A nulla sorszámot a libpg_query nem írja ki; a FOREACH ekkor is az első datumot módosítja.
                else if (node.Kind == "PLpgSQL_stmt_foreach_a") AddDatum(0);
                if (node.GetString("refname") is { } refname) result._changedParameters.Add(refname);
                // A SELECT INTO és FOR céljait a PLpgSQL_row fields tömbje nevezi meg.
                if (node.Kind == "PLpgSQL_row" && node.Json.TryGetProperty("fields", out var fields))
                    foreach (var field in fields.EnumerateArray())
                        if (field.TryGetProperty("name", out var name)) result._changedParameters.Add(name.GetString()!);
                if (node.Kind == "PLpgSQL_diag_item")
                    AddDatum(node.Json.TryGetProperty("target", out var target) ? target.GetInt32() : 0);
            }
        foreach (var query in document.Queries)
        {
            if (query.Tree is null)
            {
                result._unknownState = "A rutin egyik SQL-részének adatfüggősége nem állapítható meg. A függő SELECT önálló mérése kimarad.";
                continue;
            }
            foreach (var assignment in query.Tree.Descendants<PLAssignStmt>())
            {
                // Minősített cél esetén a blokknév után áll a változónév; az indexkifejezés nem célváltozó.
                result._changedParameters.Add(assignment.Name);
                foreach (var part in assignment.Indirection.Take(Math.Max(0, assignment.Nnames - 1)).Where(part => part.String is not null))
                    result._changedParameters.Add(part.String.Sval);
            }
            bool statement = !query.Node.Json.TryGetProperty("parseMode", out var mode) || mode.GetInt32() == 0;
            result.ReadStatement(query.Tree, statement);
        }
        foreach (var statement in function.Statements())
        {
            if (statement.Kind is "PLpgSQL_stmt_call" or "PLpgSQL_stmt_commit" or "PLpgSQL_stmt_rollback")
                result._unknownState = "A SELECT a rutin közben előálló adatállapottól függhet; ezt a részt nem futtatjuk önállóan.";
            if (statement.Kind is "PLpgSQL_stmt_dynexecute" or "PLpgSQL_stmt_dynfors" ||
                statement.Kind == "PLpgSQL_stmt_return_query" && statement.Json.TryGetProperty("dynquery", out _))
                result._unknownState = "A rutin dinamikus SQL-t használ, amelynek előkészített adatai és mellékhatásai nem ismertek. Ezt a SELECT-et önállóan nem mérjük.";
        }
        return result;

        void AddDatum(int index)
        {
            if (index >= 0 && index < function.Datums.Count && function.Datums[index].GetString("refname") is { } name)
                result._changedParameters.Add(name);
        }
    }

    /// <summary>Az SQL-törzs utasításaiból összegyűjti a külön SELECT-mérést befolyásoló írásokat.</summary>
    internal static RoutineSelectContext FromSql(ParseResult statements)
    {
        var result = new RoutineSelectContext();
        result.ReadStatement(statements, true);
        return result;
    }

    /// <summary>Jelöli a mellékhatásos utasításokat és táblamódosításokat; ismeretlen függvényt nem tekint automatikusan tiszta olvasásnak.</summary>
    private void ReadStatement(ParseResult parsed, bool statement)
    {
        try
        {
            foreach (var entry in parsed.Walk())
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
                    try { RoutineSelectSafetyGuard.ValidateSyntax("SELECT " + call.Deparse().GetValueOrThrow()); }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                    { _unknownState = "A rutin egy másik kifejezése ismeretlen mellékhatású függvényt hívhat. A függő SELECT-et nem futtatjuk önállóan."; }
                }
            }
            if (statement && parsed.Stmts.Any(s => s.Stmt.SelectStmt is null && s.Stmt.InsertStmt is null && s.Stmt.UpdateStmt is null && s.Stmt.DeleteStmt is null))
                _unknownState = "A rutin ideiglenes táblát vagy más előkészített adatállapotot kezelhet. A függő SELECT-et nem futtatjuk önállóan.";
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            if (statement) _unknownState = "A rutin egyik SQL-részének adatfüggősége nem állapítható meg. A függő SELECT önálló mérése kimarad.";
        }
    }


    /// <summary>Rövid indokot ad, ha a kiemelt SELECT bemenete vagy olvasott táblája függhet a rutin korábbi lépéseitől.</summary>
    internal string BlockReason(string sql, IReadOnlyDictionary<int, int> bindings, IReadOnlyList<RoutineInputParameter> parameters)
    {
        foreach (var index in bindings.Values)
            if (_changedParameters.Contains(parameters[index].Name))
                return $"A(z) {parameters[index].Name} paramétert a rutin módosítja vagy helyi változó takarja el; a SELECT futáskori értékét nem ismerjük.";
        var relations = new List<RangeVar>();
        foreach (var entry in (new PostgreSqlQueryParser().Parse(sql)).Walk())
        { if (entry.Node is RangeVar relation) relations.Add(relation); }
        if (_unknownState.Length > 0) return _unknownState;
        if (relations.Any(r => _writtenRelations.Contains(r.Relname)))
            return "A SELECT olyan táblából olvas, amelyet a rutin is módosít. Az önálló méréshez hiányozna a rutin közben kialakuló adatállapot.";
        return "";
    }
}
