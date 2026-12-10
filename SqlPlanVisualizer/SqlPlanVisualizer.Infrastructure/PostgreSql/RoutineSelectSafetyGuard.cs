using Npgsql;
using NpgsqlTypes;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Óvatos alkalmassági ellenőrzés az önállóan mért rutinbeli SELECT-ekhez. A rutint nem futtatja.</summary>
public static class RoutineSelectSafetyGuard
{
    private static readonly HashSet<string> Functions = new(StringComparer.Ordinal)
    {
        "abs", "ceil", "ceiling", "floor", "round", "trunc", "mod", "power", "sqrt", "sign",
        "lower", "upper", "length", "char_length", "character_length", "octet_length", "trim", "btrim", "ltrim", "rtrim", "substring", "substr", "left", "right", "replace", "concat", "concat_ws", "position", "strpos", "split_part",
        "date", "timestamp", "timestamptz", "extract", "date_trunc", "date_part", "to_char", "to_date", "make_date", "make_timestamp", "make_timestamptz", "age", "now", "transaction_timestamp", "timezone", "isfinite",
        "count", "sum", "avg", "min", "max", "bool_and", "bool_or", "every", "array_agg", "string_agg", "json_agg", "jsonb_agg", "json_build_object", "jsonb_build_object", "row_to_json", "to_json", "to_jsonb",
        "row_number", "rank", "dense_rank", "percent_rank", "cume_dist", "ntile", "lag", "lead", "first_value", "last_value", "nth_value", "unnest", "generate_series"
    };
    private static readonly HashSet<string> Types = new(StringComparer.Ordinal)
    {
        "int2", "int4", "int8", "smallint", "integer", "bigint", "numeric", "decimal", "float4", "float8", "real", "double precision",
        "text", "varchar", "character varying", "bpchar", "char", "character", "bool", "boolean", "date", "timestamp", "timestamp without time zone", "timestamptz", "timestamp with time zone", "time", "timetz", "interval", "uuid", "bytea", "json", "jsonb"
    };
    private static readonly HashSet<string> Operators = new(StringComparer.Ordinal)
    {
        "+", "-", "*", "/", "%", "^", "=", "<>", "!=", "<", ">", "<=", ">=", "||", "~~", "!~~", "~~*", "!~~*", "~", "!~", "~*", "!~*", "->", "->>", "#>", "#>>", "@>", "<@", "?", "?|", "?&", "&&"
    };
    private sealed record TableReference(string? Schema, string Name);
    private sealed class Inspection
    {
        public HashSet<TableReference> Tables { get; } = [];
        public HashSet<string> Ctes { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Functions { get; } = new(StringComparer.Ordinal);
    }

    public static void ValidateSyntax(string sql) => Inspect(sql);

    private static Inspection Inspect(string sql)
    {
        new ExplainQueryValidator().Validate(sql);
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        var result = new Inspection();
        new PostgreSqlAstWalker().Walk(parsed, 1, entry =>
        {
            switch (entry.Node)
            {
                case FuncCall function:
                    string name = BuiltinName(function.Funcname.Select(n => n.String?.Sval).ToArray());
                    if (!Functions.Contains(name))
                        throw new InvalidOperationException($"A(z) {name} függvény mellékhatása nem ellenőrizhető; ezt a SELECT-et nem futtatjuk automatikusan.");
                    result.Functions.Add(name);
                    break;
                case A_Expr expression:
                    // A BETWEEN a Name mezőben SQL-kulcsszót tárol, nem hívható operátornevet.
                    if (expression.Kind is A_Expr_Kind.AexprBetween or A_Expr_Kind.AexprNotBetween or A_Expr_Kind.AexprBetweenSym or A_Expr_Kind.AexprNotBetweenSym) break;
                    if (expression.Name.Count > 0 && !Operators.Contains(BuiltinName(expression.Name.Select(n => n.String?.Sval).ToArray())))
                        throw new InvalidOperationException("Egyéni operátort használó SELECT-et nem mérünk automatikusan.");
                    break;
                case SortBy { UseOp.Count: > 0 }:
                    throw new InvalidOperationException("Saját rendezési operátort használó SELECT-et nem mérünk automatikusan.");
                case PgSqlParser.TypeName type:
                    // Az XMLTABLE/JSON típusos oszlopait is kezeli, amelyek bemeneti konverziója nem TypeCast csomópont.
                    if (!Types.Contains(BuiltinName(type.Names.Select(n => n.String?.Sval).ToArray())))
                        throw new InvalidOperationException("Egyéni típusra alakító SELECT-et nem mérünk automatikusan.");
                    break;
                case RangeTableSample:
                    throw new InvalidOperationException("A véletlen mintavételt használó SELECT nem hasonlítható össze megbízhatóan.");
                case RangeVar table:
                    if (!string.IsNullOrEmpty(table.Catalogname))
                        throw new InvalidOperationException("Másik adatbázisra hivatkozó SELECT nem mérhető külön.");
                    if (table.Schemaname == "pg_temp" || table.Schemaname.StartsWith("pg_temp_", StringComparison.Ordinal))
                        throw new InvalidOperationException("Az ideiglenes táblát használó SELECT a rutin futási környezetétől függ; külön nem mérjük.");
                    result.Tables.Add(new(string.IsNullOrEmpty(table.Schemaname) ? null : table.Schemaname, table.Relname));
                    break;
                case CommonTableExpr cte: result.Ctes.Add(cte.Ctename); break;
            }
        });
        return result;
    }

    private static string BuiltinName(string?[] names)
    {
        if (names.Length is < 1 or > 2 || names.Any(string.IsNullOrEmpty) || names.Length == 2 && names[0] != "pg_catalog")
            throw new InvalidOperationException("Saját függvényt, típust vagy operátort használó SELECT-et nem futtatunk automatikusan.");
        return names[^1]!;
    }

    // A search_path és a READ ONLY beállítása után, az EXPLAIN vagy bármely felhasználói kifejezés kiértékelése előtt fut.
    internal static async Task ValidateEnvironmentAsync(string original, string suggested, string schema,
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token, IReadOnlyCollection<string>? routineInputNames = null)
    {
        var before = Inspect(original); var after = Inspect(suggested);
        var functionNames = before.Functions.Concat(after.Functions).ToHashSet(StringComparer.Ordinal);
        foreach (var table in before.Tables.Concat(after.Tables).Distinct())
        {
            string reference = (table.Schema is null ? "" : Quote(table.Schema) + ".") + Quote(table.Name);
            await using var find = new NpgsqlCommand("SELECT c.oid, n.nspname, c.relname FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace WHERE c.oid=pg_catalog.to_regclass($1)", connection, transaction);
            find.Parameters.AddWithValue(reference);
            uint oid; string resolved;
            await using (var reader = await find.ExecuteReaderAsync(token))
            {
                if (!await reader.ReadAsync(token))
                {
                    if (table.Schema is null && (before.Ctes.Contains(table.Name) || after.Ctes.Contains(table.Name))) continue;
                    throw new InvalidOperationException($"A(z) {reference} tábla ezen a kapcsolaton nem érhető el. A rutin közben létrehozott táblákat nem készítjük el a méréshez.");
                }
                oid = reader.GetFieldValue<uint>(0);
                resolved = Quote(reader.GetString(1)) + "." + Quote(reader.GetString(2));
            }
            // A tábla azonosítóját és definícióját az összehasonlítások alatt rögzítjük. Felhasználói SQL még nem futott.
            await using (var relationLock = new NpgsqlCommand($"LOCK TABLE ONLY {resolved} IN ACCESS SHARE MODE", connection, transaction))
                await relationLock.ExecuteNonQueryAsync(token);
            await using var check = new NpgsqlCommand("""
                SELECT c.oid=pg_catalog.to_regclass($2), c.relkind::text, c.relpersistence::text, c.relrowsecurity OR c.relforcerowsecurity, c.relhasrules,
                    EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_type t ON t.oid=a.atttypid JOIN pg_catalog.pg_namespace n ON n.oid=t.typnamespace
                        WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped AND (n.nspname<>'pg_catalog' OR t.typtype='d' OR a.attgenerated<>'')),
                    EXISTS (SELECT 1 FROM pg_catalog.pg_inherits i WHERE i.inhparent=c.oid OR i.inhrelid=c.oid),
                    EXISTS (SELECT 1 FROM pg_catalog.pg_index i JOIN pg_catalog.pg_opclass op ON op.oid=ANY(i.indclass) JOIN pg_catalog.pg_namespace n ON n.oid=op.opcnamespace
                        JOIN pg_catalog.pg_class idx ON idx.oid=i.indexrelid JOIN pg_catalog.pg_am am ON am.oid=idx.relam
                        WHERE i.indrelid=c.oid AND (n.nspname<>'pg_catalog' OR am.amname NOT IN ('btree','hash','gist','gin','spgist','brin'))),
                    (SELECT am.amname FROM pg_catalog.pg_am am WHERE am.oid=c.relam)
                FROM pg_catalog.pg_class c WHERE c.oid=$1
                """, connection, transaction);
            check.Parameters.AddWithValue(NpgsqlDbType.Oid, oid); check.Parameters.AddWithValue(resolved);
            await using (var reader = await check.ExecuteReaderAsync(token))
            {
                if (!await reader.ReadAsync(token) || !reader.GetBoolean(0) || reader.GetString(1) != "r" || reader.GetString(2) == "t" ||
                    reader.GetBoolean(3) || reader.GetBoolean(4) || reader.GetBoolean(5) || reader.GetBoolean(6) || reader.GetBoolean(7) || reader.IsDBNull(8) || reader.GetString(8) != "heap")
                    throw new InvalidOperationException($"A(z) {reference} nem ellenőrizhető egyszerű táblaként. Ideiglenes táblát, nézetet, partíciót és saját végrehajtási szabályokat használó táblát most nem mérünk külön.");
            }
            await CheckParameterNamesAsync(oid, reference, routineInputNames, connection, transaction, token);
            // A tervező egyszerű SELECT esetén is kiértékelheti az indexek és CHECK-megszorítások kifejezéseit.
            await using var expressions = new NpgsqlCommand("""
                SELECT pg_catalog.pg_get_expr(i.indexprs, i.indrelid) FROM pg_catalog.pg_index i WHERE i.indrelid=$1 AND i.indexprs IS NOT NULL
                UNION ALL SELECT pg_catalog.pg_get_expr(i.indpred, i.indrelid) FROM pg_catalog.pg_index i WHERE i.indrelid=$1 AND i.indpred IS NOT NULL
                UNION ALL SELECT pg_catalog.pg_get_expr(c.conbin, c.conrelid) FROM pg_catalog.pg_constraint c WHERE c.conrelid=$1 AND c.conbin IS NOT NULL
                """, connection, transaction);
            expressions.Parameters.AddWithValue(NpgsqlDbType.Oid, oid);
            await using var expressionReader = await expressions.ExecuteReaderAsync(token);
            while (await expressionReader.ReadAsync(token))
                functionNames.UnionWith(Inspect("SELECT " + expressionReader.GetString(0)).Functions);
        }
        // A pg_catalog a search_path első eleme, de egy pontosabban illeszkedő felhasználói túlterhelés még elsőbbséget kaphat.
        await using var overloads = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname=$1 AND p.proname=ANY($2)),
                EXISTS (SELECT 1 FROM pg_catalog.pg_operator o JOIN pg_catalog.pg_namespace n ON n.oid=o.oprnamespace WHERE n.nspname=$1)
            """, connection, transaction);
        overloads.Parameters.AddWithValue(schema); overloads.Parameters.AddWithValue(functionNames.ToArray());
        await using var overloadReader = await overloads.ExecuteReaderAsync(token);
        await overloadReader.ReadAsync(token);
        if (overloadReader.GetBoolean(0) || overloadReader.GetBoolean(1))
            throw new InvalidOperationException("A kiválasztott séma saját függvényváltozatot vagy operátort tartalmaz. Ennek mellékhatását nem tudjuk kizárni, ezért a SELECT-et nem futtatjuk.");
    }

    /// <summary>Mentés előtt újra ellenőrzi a névvel hivatkozott paraméterek feloldását; egyik SELECT-et sem futtatja.</summary>
    public static async Task ValidateParameterNamesAsync(DatabaseConnectionOptions options, string password, string original,
        string suggested, IReadOnlyCollection<string> routineInputNames, CancellationToken token = default)
    {
        if (routineInputNames.Count == 0) return;
        await using var connection = new NpgsqlConnection(PostgreSqlConnectionStringFactory.Create(options, password));
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        await using (var setup = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '10s'; SET LOCAL lock_timeout = '3s'", connection, transaction))
            await setup.ExecuteNonQueryAsync(token);
        await using (var path = new NpgsqlCommand("SELECT pg_catalog.set_config('search_path', 'pg_catalog, ' || pg_catalog.quote_ident($1) || ', pg_temp', true)", connection, transaction))
        {
            path.Parameters.AddWithValue(options.Schema);
            await path.ExecuteScalarAsync(token);
        }
        await ValidateEnvironmentAsync(original, suggested, options.Schema, connection, transaction, token, routineInputNames);
        await transaction.RollbackAsync(token);
    }

    private static async Task CheckParameterNamesAsync(uint oid, string relation, IReadOnlyCollection<string>? names,
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        if (names is null || names.Count == 0) return;
        await using var command = new NpgsqlCommand("SELECT attname FROM pg_catalog.pg_attribute WHERE attrelid=$1 AND NOT attisdropped AND attname=ANY($2) LIMIT 1", connection, transaction);
        command.Parameters.AddWithValue(NpgsqlDbType.Oid, oid); command.Parameters.AddWithValue(names.ToArray());
        if (await command.ExecuteScalarAsync(token) is string name)
            throw new InvalidOperationException($"A(z) {name} név paraméter és a(z) {relation} tábla oszlopa is lehet. A méréshez a rutinban egyértelműsíteni kell a hivatkozást.");
    }

    private static string Quote(string name) => '"' + name.Replace("\"", "\"\"") + '"';
}
