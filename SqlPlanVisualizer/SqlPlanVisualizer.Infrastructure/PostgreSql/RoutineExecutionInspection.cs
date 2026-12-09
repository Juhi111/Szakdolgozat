using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

internal sealed record RoutineTableReference(string? Schema, string Name);

/// <summary>Execution eligibility is independent of whether any SELECT rewrite was found.</summary>
internal sealed class RoutineExecutionInspection
{
    private static readonly HashSet<string> AllowedFunctions = new(StringComparer.Ordinal)
    {
        "abs", "ceil", "ceiling", "floor", "round", "trunc", "mod", "power", "sqrt", "sign",
        "lower", "upper", "length", "char_length", "character_length", "octet_length", "trim", "btrim", "ltrim", "rtrim", "substring", "substr", "left", "right", "replace", "concat", "concat_ws", "position", "strpos", "split_part",
        "date_trunc", "date_part", "to_char", "to_date", "make_date", "make_timestamp", "age", "now", "transaction_timestamp", "timezone", "isfinite",
        "count", "sum", "avg", "min", "max", "bool_and", "bool_or", "every", "array_agg", "string_agg", "json_agg", "jsonb_agg", "json_build_object", "jsonb_build_object", "row_to_json", "to_json", "to_jsonb",
        "row_number", "rank", "dense_rank", "percent_rank", "cume_dist", "ntile", "lag", "lead", "first_value", "last_value", "nth_value", "unnest", "generate_series"
    };
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "int2", "int4", "int8", "smallint", "integer", "bigint", "numeric", "decimal", "float4", "float8", "real", "double precision",
        "text", "varchar", "character varying", "bpchar", "char", "character", "bool", "boolean", "date", "timestamp", "timestamp without time zone", "timestamptz", "timestamp with time zone", "time", "timetz", "interval", "uuid", "bytea", "json", "jsonb", "record", "void"
    };
    private static readonly HashSet<string> AllowedStatements = new(StringComparer.Ordinal)
    {
        "PLpgSQL_stmt_block", "PLpgSQL_stmt_assign", "PLpgSQL_stmt_if", "PLpgSQL_stmt_case", "PLpgSQL_stmt_loop", "PLpgSQL_stmt_while", "PLpgSQL_stmt_fori", "PLpgSQL_stmt_fors", "PLpgSQL_stmt_foreach_a",
        "PLpgSQL_stmt_exit", "PLpgSQL_stmt_return", "PLpgSQL_stmt_return_next", "PLpgSQL_stmt_return_query", "PLpgSQL_stmt_raise", "PLpgSQL_stmt_assert", "PLpgSQL_stmt_execsql", "PLpgSQL_stmt_getdiag", "PLpgSQL_stmt_perform"
    };

    private RoutineExecutionInspection(ParseResult parsed, CreateFunctionStmt function, string body)
    {
        Parsed = parsed; Function = function; Body = body;
    }
    public ParseResult Parsed { get; }
    public CreateFunctionStmt Function { get; }
    public string Body { get; }
    public List<RoutineTableReference> Tables { get; } = [];
    public List<RoutineTableReference> WrittenTables { get; } = [];
    public List<RoutineTableReference> InsertedTables { get; } = [];
    public HashSet<string> CteNames { get; } = new(StringComparer.Ordinal);
    public HashSet<string> CalledFunctions { get; } = new(StringComparer.Ordinal);
    public HashSet<string> UsedOperators { get; } = new(StringComparer.Ordinal);
    public bool ReturnsVoid => !Function.IsProcedure && Function.ReturnType?.Names.LastOrDefault()?.String?.Sval == "void";
    public IReadOnlyList<FunctionParameter> InputParameters => Function.Parameters.Select(node => node.FunctionParameter)
        .Where(parameter => parameter.Mode is FunctionParameterMode.FuncParamIn or FunctionParameterMode.FuncParamDefault or FunctionParameterMode.FuncParamInout).ToArray();

    public static RoutineExecutionInspection Inspect(string definition, DatabaseRoutine routine)
    {
        var parsed = new PostgreSqlQueryParser().Parse(definition);
        var function = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.CreateFunctionStmt : null;
        if (function is null || function.Funcname.Count != 2 || function.Funcname[0].String.Sval != routine.Schema || function.Funcname[1].String.Sval != routine.Name || function.IsProcedure != (routine.Kind == "p"))
            throw new InvalidOperationException("A tesztelendő definíció nem a kiválasztott rutinhoz tartozik.");
        var options = function.Options.Select(node => node.DefElem).ToArray();
        if (options.Any(option => option.Defname is "security" or "set" or "support" or "transform"))
            throw new InvalidOperationException("A saját jogosultságú, munkamenet-beállítású vagy bővítményt használó rutin teljes tesztje még nem támogatott.");
        string? language = options.FirstOrDefault(option => option.Defname == "language")?.Arg.String?.Sval;
        var source = options.FirstOrDefault(option => option.Defname == "as")?.Arg.List;
        if (source?.Items.Count != 1 || source.Items[0].String is null)
            throw new InvalidOperationException("A teljes teszthez egyetlen szöveges rutintörzs szükséges.");
        if (function.ReturnType is not null && !IsSupportedType(function.ReturnType))
            throw new InvalidOperationException("Egyéni visszatérési típust a teljes rutinteszt még nem támogat.");
        var result = new RoutineExecutionInspection(parsed, function, source.Items[0].String.Sval);
        foreach (var parameter in function.Parameters.Select(node => node.FunctionParameter))
        {
            if (parameter.Mode == FunctionParameterMode.FuncParamVariadic || !IsSupportedType(parameter.ArgType))
                throw new InvalidOperationException("A rutin egyik paramétertípusa vagy paramétermódja még nem támogatott a teljes tesztben.");
        }
        if (language == "plpgsql")
        {
            var document = PlpgsqlRoutineDocument.Parse(definition);
            if (document.TestBlockReasons.Count > 0) throw new InvalidOperationException(string.Join(" ", document.TestBlockReasons));
            if (document.Statements.Any(statement => !AllowedStatements.Contains(statement)))
                throw new InvalidOperationException("A rutin egy olyan PL/pgSQL-műveletet tartalmaz, amelyet még nem tudunk elkülönítve tesztelni.");
            foreach (var variable in document.Variables)
            {
                if (!IsSupportedLocalType(variable.TypeName))
                    throw new InvalidOperationException($"A(z) {variable.Name} helyi változó típusa ({variable.TypeName}) még nem támogatott a teljes tesztben.");
            }
            foreach (var expression in document.Expressions)
            {
                string sql = expression.Sql;
                if (expression.ParseMode is >= 3 and <= 5)
                {
                    var assignment = PlpgsqlNativeParser.Scan(sql).FirstOrDefault(token => token.Text is ":=" or "=");
                    if (assignment is null) throw new InvalidOperationException("A helyi értékadás nem készíthető elő a teszthez.");
                    sql = "SELECT " + sql[assignment.End..];
                }
                else if (expression.ParseMode == 2) sql = "SELECT " + sql;
                else if (expression.ParseMode != 0) throw new InvalidOperationException("A rutin egyik kifejezése még nem támogatott a teljes tesztben.");
                result.InspectSql(sql);
            }
        }
        else if (language == "sql") result.InspectSql(result.Body);
        else throw new InvalidOperationException("Csak SQL- és PL/pgSQL-nyelvű rutin tesztelhető.");
        return result;
    }

    internal void InspectSql(string sql)
    {
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        if (parsed.Stmts.Any(statement => statement.Stmt.SelectStmt is null && statement.Stmt.InsertStmt is null && statement.Stmt.UpdateStmt is null && statement.Stmt.DeleteStmt is null))
            throw new InvalidOperationException("A teljes teszt SELECT, INSERT, UPDATE és DELETE utasításokat támogat. DDL, ideiglenes tábla, CALL és dinamikus SQL még nem tesztelhető.");
        new PostgreSqlAstWalker().Walk(parsed, 1, entry => { if (entry.Node is CommonTableExpr cte) CteNames.Add(cte.Ctename); });
        new PostgreSqlAstWalker().Walk(parsed, 1, entry =>
        {
            switch (entry.Node)
            {
                case FuncCall function:
                    var names = function.Funcname.Select(node => node.String?.Sval ?? "").ToArray();
                    if (names.Length is < 1 or > 2 || names.Length == 2 && names[0] != "pg_catalog" || !AllowedFunctions.Contains(names[^1]))
                        throw new InvalidOperationException($"A(z) {string.Join('.', names)} függvény hívását a teljes rutinteszt még nem támogatja. Külső vagy saját függvényt nem futtatunk automatikusan.");
                    CalledFunctions.Add(names[^1]);
                    break;
                case A_Expr expression:
                    if (expression.Name.Count > 1 && expression.Name[0].String?.Sval != "pg_catalog")
                        throw new InvalidOperationException("Egyéni operátort a teljes rutinteszt még nem támogat.");
                    if (expression.Name.LastOrDefault()?.String?.Sval is { } op) UsedOperators.Add(op);
                    break;
                case TypeCast cast when !IsSupportedType(cast.TypeName):
                    throw new InvalidOperationException("Egyéni típusra történő átalakítást a teljes rutinteszt még nem támogat.");
                case RangeTableSample:
                    throw new InvalidOperationException("A TABLESAMPLE mintavételt használó rutin teljes tesztje még nem támogatott.");
                case RangeVar table:
                    if (!string.IsNullOrEmpty(table.Catalogname)) throw new InvalidOperationException("Másik adatbázisra hivatkozó táblanév nem támogatott.");
                    Tables.Add(new(string.IsNullOrEmpty(table.Schemaname) ? null : table.Schemaname, table.Relname));
                    break;
                case InsertStmt insert: AddWrite(insert.Relation); InsertedTables.Add(new(string.IsNullOrEmpty(insert.Relation.Schemaname) ? null : insert.Relation.Schemaname, insert.Relation.Relname)); break;
                case UpdateStmt update: AddWrite(update.Relation); break;
                case DeleteStmt delete: AddWrite(delete.Relation); break;
                case SetToDefault:
                    throw new InvalidOperationException("DEFAULT értékadás még nem támogatott a teljes rutintesztben.");
                case SelectStmt { IntoClause: not null }:
                    throw new InvalidOperationException("SQL SELECT INTO táblalétrehozás nem támogatott a teljes tesztben.");
            }
        });
        void AddWrite(RangeVar table) => WrittenTables.Add(new(string.IsNullOrEmpty(table.Schemaname) ? null : table.Schemaname, table.Relname));
    }

    public string Shape()
    {
        var parsed = Parsed.Clone();
        var function = parsed.Stmts[0].Stmt.CreateFunctionStmt;
        function.Options.Single(node => node.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval = "";
        function.Replace = false;
        return RoutineSqlPreparation.Deparse(parsed);
    }
    public string CloneDefinition(string schema)
    {
        var parsed = Parsed.Clone();
        var function = parsed.Stmts[0].Stmt.CreateFunctionStmt;
        function.Funcname[0].String.Sval = schema;
        function.Replace = false;
        // Every input is explicit; clone creation must not bind or evaluate default expressions.
        foreach (var parameter in function.Parameters.Select(node => node.FunctionParameter)) parameter.Defexpr = null;
        return RoutineSqlPreparation.Deparse(parsed);
    }
    public string Invocation(string schema, IReadOnlyList<string> values)
    {
        if (values.Count != InputParameters.Count) throw new ArgumentException("Minden bemenő paraméterhez adj meg egy tesztértéket.");
        var arguments = new List<string>();
        int input = 0;
        foreach (var parameter in Function.Parameters.Select(node => node.FunctionParameter))
        {
            if (parameter.Mode is FunctionParameterMode.FuncParamOut or FunctionParameterMode.FuncParamTable)
            {
                if (Function.IsProcedure) arguments.Add(Constant("NULL", parameter.ArgType));
                continue;
            }
            if (string.IsNullOrWhiteSpace(values[input]))
                throw new ArgumentException($"Add meg a(z) {(parameter.Name.Length > 0 ? parameter.Name : "$" + (input + 1))} paraméter értékét.");
            arguments.Add(Constant(values[input++], parameter.ArgType));
        }
        string call = $"{Quote(schema)}.{Quote(Function.Funcname[1].String.Sval)}({string.Join(", ", arguments)})";
        return Function.IsProcedure ? "CALL " + call : "SELECT * FROM " + call;
    }
    private static string Constant(string sql, PgSqlParser.TypeName type)
    {
        var parsed = new PostgreSqlQueryParser().Parse("SELECT " + sql);
        var select = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.SelectStmt : null;
        if (select is null || select.TargetList.Count != 1 || select.FromClause.Count != 0 || select.WhereClause is not null || select.WithClause is not null || select.Op != SetOperation.SetopNone || select.TargetList[0].ResTarget.Name.Length != 0 ||
            select.SortClause.Count != 0 || select.GroupClause.Count != 0 || select.HavingClause is not null || select.LimitCount is not null || select.LimitOffset is not null || select.IntoClause is not null || select.LockingClause.Count != 0 || select.DistinctClause.Count != 0 || select.TargetList[0].ResTarget.Val.AConst is null)
            throw new ArgumentException("Tesztértékként egyetlen szám, idézőjeles szöveg vagy dátum, logikai érték vagy NULL adható meg.");
        select.TargetList[0].ResTarget.Val = new() { TypeCast = new() { Arg = select.TargetList[0].ResTarget.Val.Clone(), TypeName = type.Clone() } };
        return RoutineSqlPreparation.Deparse(parsed).Trim().TrimEnd(';')[7..];
    }
    private static bool IsSupportedLocalType(string type)
    {
        if (type.Contains('%')) return false;
        try
        {
            var parsed = new PostgreSqlQueryParser().Parse("SELECT NULL::" + type);
            return parsed.Stmts.Count == 1 && parsed.Stmts[0].Stmt.SelectStmt is { TargetList.Count: 1 } select &&
                select.TargetList[0].ResTarget.Val.TypeCast is { } cast && IsSupportedType(cast.TypeName);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { return false; }
    }
    private static bool IsSupportedType(PgSqlParser.TypeName type) => type.Names.Count is 1 or 2 &&
        (type.Names.Count == 1 || type.Names[0].String?.Sval == "pg_catalog") && AllowedTypes.Contains(type.Names.Last().String?.Sval ?? "");
    internal static string Quote(string identifier) => '"' + identifier.Replace("\"", "\"\"") + '"';
}
