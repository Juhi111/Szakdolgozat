using Google.Protobuf;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Közös AST-segédek. Nem szövegcserével módosítják az SQL-t.</summary>
internal static class RewriteAst
{
    public static ParseResult Parse(string sql) => new PostgreSqlQueryParser().Parse(sql);
    public static string Op(A_Expr? expr) => expr?.Kind == A_Expr_Kind.AexprOp && expr.Name.Count == 1 ? expr.Name[0].String?.Sval ?? "" : "";
    public static string ReverseComparison(string op) => op switch { "<" => ">", "<=" => ">=", ">" => "<", ">=" => "<=", _ => op };
    /// <summary>Csak minősítetlen vagy pg_catalog-beli nevet ismer fel beépítettként; egyéni sémában nem találgat.</summary>
    public static string GetFunctionName(FuncCall function) => function.Funcname.Count == 1 ? function.Funcname[0].String?.Sval ?? "" :
        function.Funcname.Count == 2 && function.Funcname[0].String?.Sval == "pg_catalog" ? function.Funcname[1].String?.Sval ?? "" : "";
    public static bool IsColumnReference(Node? node) => node?.ColumnRef is { } column && column.Fields.Count > 0 && column.Fields.All(f => f.String is not null);
    /// <summary>A névrészeket pontosan egyezteti; alias- vagy sémaátnevezést nem tekint automatikusan azonosnak.</summary>
    public static bool SameColumn(Node? a, Node? b) => IsColumnReference(a) && IsColumnReference(b) &&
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
    /// <summary>Az egész és szövegliterál eltérő kulcsot kap; kolláció alapján nem vonunk össze különböző szövegeket.</summary>
    public static string LiteralKey(Node node) => node.AConst.Ival is not null ? "i:" + node.AConst.Ival.Ival : "s:" + node.AConst.Sval.Sval;
    /// <summary>Csak nem üres, egységes egész- vagy szövegliterál-listát fogad el, NULL és vegyes típus nélkül.</summary>
    public static bool Homogeneous(IEnumerable<Node> values)
    {
        var list = values.ToList();
        return list.Count > 0 && list.All(Literal) && list.All(n => (n.AConst.Ival is not null) == (list[0].AConst.Ival is not null));
    }
    /// <summary>Egyszerű beépített típusnevet vizsgál; tömböt és hossz/pontosság-módosítót nem tekint ugyanannak.</summary>
    public static bool Type(TypeName type, string name) => type.ArrayBounds.Count == 0 && type.Typmods.Count == 0 &&
        (type.Names.Count == 1 && type.Names[0].String?.Sval == name || type.Names.Count == 2 &&
         type.Names[0].String?.Sval == "pg_catalog" && type.Names[1].String?.Sval == name);
    // A rutinok védett helyőrzőinek típusjelölése nem soronkénti oszlopkonverzió.
    public static bool ParameterTypeCast(TypeCast cast) => cast.Arg?.ParamRef is { Number: > 0 } &&
        new[] { "int2", "int4", "int8", "numeric", "text", "bool", "date", "timestamp", "timestamptz", "uuid" }.Any(name => Type(cast.TypeName, name));
    public static bool IsSimpleSingleTableSelect(SelectStmt? select) => select is not null && select.Op == SetOperation.SetopNone &&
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
        scopes.AddRange(parsed.Descendants<SelectStmt>().Where(select => select.Op == SetOperation.SetopNone));
        return scopes;
    }

    /// <summary>A FROM közvetlen tábláit gyűjti; USING/NATURAL, származtatott tábla vagy átnevezett JOIN esetén nem következtet.</summary>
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

    /// <summary>A gyökérrel együtt járja be a részfát, ezért egy magában álló csomópont is találat lehet.</summary>
    public static bool Contains(IMessage node, Func<IMessage, bool> predicate)
    {
        var root = node is Node wrapper ? wrapper.Unwrap() : node;
        return root is not null && predicate(root) || node.Walk().Any(entry => predicate(entry.Node));
    }
    // Csak az adott lekérdezési szint logikai feltételei jelöltek; alkérdésbe itt nem lépünk be.
    public static List<Node> Predicates(SelectStmt select, bool includeNegated = true)
    {
        var result = new List<Node>();
        void Add(Node? condition)
        {
            if (condition is null) return;
            new SelectStmt { WhereClause = condition }.Walk(visit =>
            {
                if (!includeNegated && visit.Node is BoolExpr { Boolop: BoolExprType.NotExpr })
                    return WalkAction.SkipChildren;
                result.Add(visit.Node.AsNode());
                return visit.Node is BoolExpr ? WalkAction.Continue : WalkAction.SkipChildren;
            });
        }
        Add(select.WhereClause);
        Add(select.HavingClause);
        var from = new SelectStmt();
        from.FromClause.Add(select.FromClause);
        from.Walk(visit =>
        {
            if (visit.Node is not JoinExpr join) return WalkAction.SkipChildren;
            Add(join.Quals);
            return WalkAction.Continue;
        });
        return result;
    }

    /// <summary>Csak az AND-láncot lapítja ki; az OR, NOT és allekérdés egyetlen önálló tag marad.</summary>
    public static List<Node> Conjuncts(Node? condition)
    {
        var result = new List<Node>();
        if (condition is null) return result;
        new SelectStmt { WhereClause = condition }.Walk(visit =>
        {
            if (visit.Node is BoolExpr { Boolop: BoolExprType.AndExpr }) return WalkAction.Continue;
            result.Add(visit.Node.AsNode());
            return WalkAction.SkipChildren;
        });
        return result;
    }
}
