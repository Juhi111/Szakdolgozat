using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>A feldolgozott PostgreSQL-szintaxisfa közös SQL-előállítója.</summary>
internal static class RoutineSqlPreparation
{
    /// <summary>A rutinfejléc paraméterneveit idézi a parser kiírási sajátossága miatt, majd visszaparszolással ellenőrzi a szöveget.</summary>
    internal static string Deparse(ParseResult parsed)
    {
        bool routine = parsed.Stmts.Any(statement => statement.Stmt.CreateFunctionStmt is not null);
        if (routine)
        {
            // A pgsqlparser 1.0.0 és 2.1.0 a rutinparaméterek nevét idézőjelezés nélkül írja ki.
            // Csak a generálás másolatán javítjuk; a bemeneti AST nevei változatlanok maradnak.
            parsed = parsed.Clone();
            foreach (var statement in parsed.Stmts)
                if (statement.Stmt.CreateFunctionStmt is { } function)
                    foreach (var node in function.Parameters)
                        if (node.FunctionParameter.Name is { Length: > 0 } name)
                            node.FunctionParameter.Name = PgIdentifier.Quote(name);
        }
        var result = Parser.Deparse(parsed);
        if (result.Error is not null || result.Value is null) throw new InvalidOperationException("Az SQL előállítása nem sikerült.");
        if (routine) _ = new PostgreSqlQueryParser().Parse(result.Value);
        return result.Value;
    }
}
