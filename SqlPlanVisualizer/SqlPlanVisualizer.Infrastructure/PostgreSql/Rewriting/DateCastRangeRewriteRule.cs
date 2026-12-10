using System.Globalization;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class DateCastRangeRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "DATE_CAST_RANGE_REWRITE";
    protected override string Title => "Dátumra alakítás helyett napi időintervallum";
    protected override string Explanation => "A dátumra alakított oszlop összehasonlítását közvetlen időhatárokkal fejeztük ki. Az oszlopon így nincs cast, ami segítheti egy megfelelő index használatát.";
    protected override string Preconditions => "Beépített date, timestamp vagy timestamptz oszlophoz, DATE literállal, 'YYYY-MM-DD' alakú dátummal vagy ismert date paraméterrel használható, BETWEEN esetén is. Véges dátumot adj meg, amelyhez a következő nap is létezik; az infinity értékek nem támogatottak. Időzónás oszlopnál azonos időzónával hasonlítsd össze a változatokat; a napkezdetet érintő óraátállítás külön ellenőrzést igényel.";
    internal static string Reverse(string op) => op switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", _ => op };

    protected override Node PredicateForRewrite(Node predicate) => OriginalDatePredicate(predicate);
    protected override Node? Rewrite(Node predicate) => BuildRange(predicate, legacy: false);

    // Csak a szabály korábbi változata által előállított pontos CASE-mintát bontjuk ki.
    // A visszaadott feltételből oldjuk fel az egyetlen forrásoszlopot és keressük a tesztértékeket is.
    internal static Node OriginalDatePredicate(Node predicate)
    {
        if (predicate.CaseExpr is not { Arg: null, Args.Count: 1, Defresult: not null } guarded)
            return predicate;
        var expected = BuildRange(guarded.Defresult, legacy: true);
        return expected?.CaseExpr is not null && ComparableSql(predicate) == ComparableSql(expected)
            ? guarded.Defresult : predicate;
    }

    private static string ComparableSql(Node predicate)
    {
        var copy = predicate.Clone();
        var dateType = RewriteAst.Expression("NULL::pg_catalog.date").TypeCast.TypeName;
        var nodes = new List<Node>();
        new PostgreSqlAstWalker().Walk(copy, 1, entry => { if (entry.Node is Node node) nodes.Add(node); });
        foreach (var node in nodes)
            if (node.TypeCast is { } cast && RewriteAst.Type(cast.TypeName, "date"))
            {
                // A mentett rutin betöltése ismét hozzáadja a paraméter deklarált típuskonverzióját. Az azonos
                // beépített DATE-konverziók a sémamegjelöléstől függetlenül ugyanazt jelentik.
                while (cast.Arg.TypeCast is { } inner && RewriteAst.Type(inner.TypeName, "date"))
                    cast.Arg = inner.Arg;
                cast.TypeName = dateType.Clone();
            }
        var select = RewriteAst.Parse("SELECT 1 WHERE TRUE");
        select.Stmts[0].Stmt.SelectStmt.WhereClause = copy;
        return RoutineSqlPreparation.Deparse(select);
    }

    private static Node? BuildRange(Node predicate, bool legacy)
    {
        var expression = predicate.AExpr;
        if (expression?.Kind == A_Expr_Kind.AexprBetween && DateColumn(expression.Lexpr) is { } betweenColumn &&
            expression.Rexpr?.List?.Items is { Count: 2 } bounds &&
            TryBound(bounds[0], legacy, out var first) && TryBound(bounds[1], legacy, out var last))
        {
            string column = RewriteAst.ColumnSql(betweenColumn);
            string range = $"{column} >= {first.Lower} AND {column} < {last.Upper}";
            return Finish(predicate, range, first.Guard, last.Guard);
        }
        string op = RewriteAst.Op(expression);
        if (op is not ("=" or "<>" or "<" or "<=" or ">" or ">="))
            return null;
        Node? left = expression!.Lexpr, right = expression.Rexpr;
        if (DateColumn(left) is null && DateColumn(right) is not null)
        {
            (left, right) = (right, left);
            op = Reverse(op);
        }
        if (DateColumn(left) is not { } target || !TryBound(right, legacy, out var bound))
            return null;
        return Finish(predicate, ParameterizedDatePredicate.Range(RewriteAst.ColumnSql(target), op, bound.Lower, bound.Upper), bound.Guard);
    }

    private static Node? DateColumn(Node? node)
    {
        if (node?.TypeCast is { } cast && RewriteAst.Type(cast.TypeName, "date") && RewriteAst.Column(cast.Arg))
            return cast.Arg;
        if (node?.FuncCall is { } function && RewriteAst.Name(function) == "date" && function.Args.Count == 1 &&
            function.Over is null && function.AggFilter is null && !function.AggDistinct && function.AggOrder.Count == 0 &&
            !function.AggStar && !function.AggWithinGroup && RewriteAst.Column(function.Args[0]))
            return function.Args[0];
        return null;
    }

    private sealed record DateBound(string Lower, string Upper, string? Guard = null);
    private static bool TryBound(Node? node, bool legacy, out DateBound bound)
    {
        bound = null!;
        if (ParameterizedDatePredicate.TryParameter(node, ["date"], out string parameter))
        {
            if (legacy)
            {
                string safeDate = $"greatest(DATE '0001-01-01', least({parameter}, DATE '9998-12-31'))";
                bound = new(safeDate, $"({safeDate} + 1)", $"{parameter} BETWEEN DATE '0001-01-01' AND DATE '9998-12-31'");
                return true;
            }
            // A feltétel véges dátumot vár, amelynek következő napja még ábrázolható.
            // A DATE határok megtartásával a felesleges TIMESTAMP-konverziót is elkerüljük.
            bound = new(parameter, $"({parameter} + 1)");
            return true;
        }
        // A puszta szöveget itt a másik operandus DATE típusa határozza meg. Más explicit típust nem hagyunk el.
        var literal = node?.TypeCast is { } date ? RewriteAst.Type(date.TypeName, "date") ? date.Arg : null : node;
        if (!RewriteAst.Text(literal, out string text) ||
            !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) || start == DateOnly.MaxValue)
            return false;
        string end = start.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bound = new($"DATE '{text}'", $"DATE '{end}'");
        return true;
    }

    private static Node Finish(Node original, string range, params string?[] guards)
    {
        var conditions = guards.Where(condition => condition is not null).Distinct().ToArray();
        return conditions.Length == 0 ? RewriteAst.Expression(range) :
            ParameterizedDatePredicate.Guard(original, string.Join(" AND ", conditions.Select(condition => "(" + condition + ")")), range);
    }
}
