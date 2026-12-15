using Google.Protobuf;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Közös AST-segédek. Nem szövegcserével módosítják az SQL-t.</summary>
internal static class RewriteAst
{
    public static ParseResult Parse(string sql) => new PostgreSqlQueryParser().Parse(sql);
    public static Node Expression(string sql) => Parse("SELECT 1 WHERE " + sql).Stmts[0].Stmt.SelectStmt.WhereClause;
    public static string Op(A_Expr? expr) => expr?.Kind == A_Expr_Kind.AexprOp && expr.Name.Count == 1 ? expr.Name[0].String?.Sval ?? "" : "";
    public static string ReverseComparison(string op) => op switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", _ => op };
    public static string Name(FuncCall function) => function.Funcname.Count == 1 ? function.Funcname[0].String?.Sval ?? "" :
        function.Funcname.Count == 2 && function.Funcname[0].String?.Sval == "pg_catalog" ? function.Funcname[1].String?.Sval ?? "" : "";
    public static bool Column(Node? node) => node?.ColumnRef is { } column && column.Fields.Count > 0 && column.Fields.All(f => f.String is not null);
    public static bool SameColumn(Node? a, Node? b) => Column(a) && Column(b) &&
        a!.ColumnRef.Fields.Select(f => f.String.Sval).SequenceEqual(b!.ColumnRef.Fields.Select(f => f.String.Sval));
    public static bool Integer(Node? node, out int value)
    {
        value = node?.AConst?.Ival?.Ival ?? 0;
        return node?.AConst is { Isnull: false, Ival: not null };
    }
    public static bool Text(Node? node, out string value)
    {
        value = node?.AConst?.Sval?.Sval ?? "";
        return node?.AConst is { Isnull: false, Sval: not null };
    }
    public static bool Literal(Node node) => node.AConst is { Isnull: false } c && (c.Ival is not null || c.Sval is not null);
    public static string LiteralKey(Node node) => node.AConst.Ival is not null ? "i:" + node.AConst.Ival.Ival : "s:" + node.AConst.Sval.Sval;
    public static bool Homogeneous(IEnumerable<Node> values)
    {
        var list = values.ToList();
        return list.Count > 0 && list.All(Literal) && list.All(n => (n.AConst.Ival is not null) == (list[0].AConst.Ival is not null));
    }
    public static Node Binary(Node left, string op, Node right)
    {
        var node = Expression("0 = 0");
        node.AExpr.Name[0].String.Sval = op;
        node.AExpr.Lexpr = left.Clone();
        node.AExpr.Rexpr = right.Clone();
        return node;
    }
    public static Node And(IEnumerable<Node> nodes)
    {
        var list = nodes.ToList();
        if (list.Count == 1)
            return list[0];
        var expression = new BoolExpr { Boolop = BoolExprType.AndExpr };
        expression.Args.Add(list);
        return new Node { BoolExpr = expression };
    }
    public static string ColumnSql(Node node) => string.Join(".", node.ColumnRef.Fields.Select(f => "\"" + f.String.Sval.Replace("\"", "\"\"") + "\""));
    public static bool Type(TypeName type, string name) => type.ArrayBounds.Count == 0 && type.Typmods.Count == 0 &&
        (type.Names.Count == 1 && type.Names[0].String?.Sval == name || type.Names.Count == 2 &&
         type.Names[0].String?.Sval == "pg_catalog" && type.Names[1].String?.Sval == name);
    public static bool Supported(SelectStmt? select) => select is not null && select.Op == SetOperation.SetopNone &&
        select.IntoClause is null && select.LockingClause.Count == 0 &&
        select.FromClause.Count == 1 && select.FromClause[0].RangeVar is not null;
    // Minden feltétel a saját SELECT-szintjén marad. A korrelált hivatkozást nem oldjuk fel
    // hallgatólagosan egy másik lekérdezési szint táblájára.
    public static List<SelectStmt> QueryScopes(ParseResult parsed)
    {
        var scopes = new List<SelectStmt>();
        // Adatmódosító CTE-kben és zároló utasításokban nem adunk átírási javaslatot.
        if (Contains(parsed, n => n is CommonTableExpr c && c.Ctequery?.SelectStmt is null ||
            n is SelectStmt q && (q.IntoClause is not null || q.LockingClause.Count > 0)))
            return scopes;
        new PostgreSqlAstWalker().Walk(parsed, 1, entry =>
        {
            if (entry.Node is SelectStmt select && select.Op == SetOperation.SetopNone)
                scopes.Add(select);
        });
        return scopes;
    }

    public static HashSet<string> CteNames(ParseResult parsed)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        Contains(parsed, n => { if (n is CommonTableExpr c) names.Add(c.Ctename); return false; });
        return names;
    }

    public static List<RangeVar>? DirectRelations(SelectStmt select)
    {
        var relations = new List<RangeVar>();
        bool Visit(Node node)
        {
            if (node.RangeVar is { } relation && relation.Alias?.Colnames.Count is not > 0)
            {
                relations.Add(relation);
                return true;
            }
            return node.JoinExpr is { Alias: null, IsNatural: false } join && join.UsingClause.Count == 0 && Visit(join.Larg) && Visit(join.Rarg);
        }
        return select.FromClause.Count > 0 && select.FromClause.All(Visit) ? relations : null;
    }

    public static bool Contains(IMessage node, Func<IMessage, bool> predicate)
    {
        bool found = false;
        new PostgreSqlAstWalker().Walk(node, 1, entry => { if (predicate(entry.Node)) found = true; });
        return found;
    }
    public static List<(Node Node, Action<Node> Replace)> PredicateSlots(SelectStmt select, bool includeNegated = true)
    {
        var result = new List<(Node Node, Action<Node> Replace)>();
        void Visit(Node? node, Action<Node> replace)
        {
            if (node is null)
                return;
            if (!includeNegated && node.BoolExpr is { Boolop: BoolExprType.NotExpr })
                return;
            result.Add((node, replace)); // Az OR feltétel is jelölt marad az OR -> IN átíráshoz.
            if (node.BoolExpr is { } boolean)
                for (int i = 0; i < boolean.Args.Count; i++)
                {
                    int index = i;
                    Visit(boolean.Args[i], n => boolean.Args[index] = n);
                }
        }
        void Join(Node node)
        {
            if (node.JoinExpr is not { } join)
                return;
            Visit(join.Quals, n => join.Quals = n);
            Join(join.Larg);
            Join(join.Rarg);
        }
        Visit(select.WhereClause, n => select.WhereClause = n);
        Visit(select.HavingClause, n => select.HavingClause = n);
        foreach (var from in select.FromClause)
            Join(from);
        return result;
    }

    public static List<(Node Node, Action<Node> Replace)> Slots(SelectStmt select, bool having = false)
    {
        var result = new List<(Node, Action<Node>)>();
        void Visit(Node? node, Action<Node> replace)
        {
            if (node is null)
                return;
            if (node.BoolExpr is { Boolop: BoolExprType.AndExpr } boolean)
            {
                for (int i = 0; i < boolean.Args.Count; i++)
                {
                    int index = i;
                    Visit(boolean.Args[i], n => boolean.Args[index] = n);
                }
            }
            else
                result.Add((node, replace));
        }
        if (having)
            Visit(select.HavingClause, n => select.HavingClause = n);
        else
            Visit(select.WhereClause, n => select.WhereClause = n);
        return result;
    }
}
