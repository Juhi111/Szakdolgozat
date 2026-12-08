using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Egy SQL-nyelvű függvény SELECT törzsének előkészítése konkrét tesztértékekkel.</summary>
public sealed class RoutineSqlPreparation
{
    private readonly ParseResult _body;
    private readonly IReadOnlyList<FunctionParameter> _parameters;
    public string BodySql => Deparse(_body);
    public IReadOnlyList<(string Name, string Type)> Parameters => _parameters.Select((p, i) =>
        (string.IsNullOrEmpty(p.Name) ? "$" + (i + 1) : p.Name, p.ArgType.Names.Last().String.Sval)).ToArray();
    private RoutineSqlPreparation(ParseResult body, IReadOnlyList<FunctionParameter> parameters) { _body = body; _parameters = parameters; }

    public static RoutineSqlPreparation Parse(string definition)
    {
        var parsed = new PostgreSqlQueryParser().Parse(definition);
        var function = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.CreateFunctionStmt : null;
        if (function is null)
            throw new InvalidOperationException("Automatikusan egy SQL-nyelvű függvény vagy eljárás SELECT törzsét tudjuk átvenni.");
        var options = function.Options.Select(n => n.DefElem).ToArray();
        if (options.FirstOrDefault(o => o.Defname == "language")?.Arg.String?.Sval != "sql")
            throw new InvalidOperationException("A PL/pgSQL vezérlési szerkezetek és helyi változók még nem vehetők át automatikusan. Másold ki a vizsgálandó SELECT-et, és helyettesítsd a változóit konkrét értékekkel.");
        if (options.Any(o => o.Defname is "security" or "set"))
            throw new InvalidOperationException("A saját jogosultsági vagy munkamenet-beállítású függvény törzsét külön kell előkészíteni.");
        var source = options.FirstOrDefault(o => o.Defname == "as")?.Arg.List;
        if (source?.Items.Count != 1 || source.Items[0].String is null)
            throw new InvalidOperationException("Ez a függvénytörzs nem vehető át automatikusan.");
        string sql = source.Items[0].String.Sval;
        return FromSelect(function, sql, requireSingleSelectLevel: true);
    }

    internal static RoutineSqlPreparation FromSelect(CreateFunctionStmt function, string sql, bool requireSingleSelectLevel = false)
    {
        new ExplainQueryValidator().Validate(sql);
        var body = new PostgreSqlQueryParser().Parse(sql);
        int selects = 0;
        new PostgreSqlAstWalker().Walk(body, 1, e => { if (e.Node is SelectStmt) selects++; });
        if (requireSingleSelectLevel && selects != 1)
            throw new InvalidOperationException("A több lekérdezési szintet tartalmazó függvénytörzset egyelőre külön SELECT-ként készítsd elő.");
        var parameters = new List<FunctionParameter>();
        foreach (var node in function.Parameters)
        {
            var parameter = node.FunctionParameter;
            if (!function.IsProcedure && parameter.Mode is (FunctionParameterMode.FuncParamOut or FunctionParameterMode.FuncParamTable)) continue;
            if (parameter.Mode is not (FunctionParameterMode.FuncParamIn or FunctionParameterMode.FuncParamDefault) || !SupportedType(parameter.ArgType))
                throw new InvalidOperationException("A függvény egyik paraméterének módja vagy típusa még nem támogatott az automatikus átvételben.");
            parameters.Add(parameter);
        }
        return new(body, parameters);
    }

    private static bool SupportedType(PgSqlParser.TypeName type) => type.ArrayBounds.Count == 0 &&
        (type.Names.Count == 1 || type.Names.Count == 2 && type.Names[0].String?.Sval == "pg_catalog") &&
        type.Names.Last().String?.Sval is "int2" or "int4" or "int8" or "numeric" or "float4" or "float8" or "text" or "varchar" or "bpchar" or "bool" or "date" or "timestamp" or "timestamptz" or "uuid";

    public string BuildSql(IReadOnlyList<string> values, string? bodySql = null)
    {
        if (values.Count != _parameters.Count) throw new ArgumentException("Minden paraméterhez adj meg értéket.");
        var replacements = new List<Node>();
        for (int i = 0; i < values.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(values[i])) throw new ArgumentException($"Add meg a(z) {Parameters[i].Name} paraméter értékét.");
            var value = new PostgreSqlQueryParser().Parse("SELECT " + values[i]);
            var select = value.Stmts.Count == 1 ? value.Stmts[0].Stmt.SelectStmt : null;
            if (select is null || select.TargetList.Count != 1 || select.FromClause.Count != 0 || select.WhereClause is not null ||
                select.TargetList[0].ResTarget.Name.Length != 0 || select.SortClause.Count != 0 || select.GroupClause.Count != 0 ||
                select.HavingClause is not null || select.LimitCount is not null || select.LimitOffset is not null || select.WithClause is not null ||
                select.IntoClause is not null || select.LockingClause.Count != 0 || select.DistinctClause.Count != 0 || select.Op != SetOperation.SetopNone)
                throw new ArgumentException("Paraméterként egyetlen konstans értéket adj meg, például 42 vagy '2025-01-01'.");
            var expression = select.TargetList[0].ResTarget.Val;
            if (expression.AConst is null)
                throw new ArgumentException("Paraméterként csak szám, idézőjeles szöveg/dátum, logikai érték vagy NULL adható meg.");
            replacements.Add(new Node { TypeCast = new() { Arg = expression.Clone(), TypeName = _parameters[i].ArgType.Clone() } });
        }
        var result = bodySql is null ? _body.Clone() : new PostgreSqlQueryParser().Parse(bodySql);
        var nodes = new List<Node>();
        new PostgreSqlAstWalker().Walk(result, 1, e => { if (e.Node is Node n) nodes.Add(n); });
        foreach (var node in nodes)
        {
            int index = node.ParamRef is { } positional ? positional.Number - 1 :
                node.ColumnRef is { Fields.Count: 1 } column ? _parameters.ToList().FindIndex(p => p.Name.Length > 0 && p.Name == column.Fields[0].String?.Sval) : -1;
            if (node.ParamRef is not null && (index < 0 || index >= replacements.Count)) throw new ArgumentException("Ismeretlen paraméterhivatkozás a függvénytörzsben.");
            if (index >= 0) node.TypeCast = replacements[index].TypeCast.Clone();
        }
        string sql = Deparse(result);
        new ExplainQueryValidator().Validate(sql);
        return sql;
    }

    internal static string Deparse(ParseResult parsed)
    {
        var result = Parser.Deparse(parsed);
        if (result.Error is not null || result.Value is null) throw new InvalidOperationException("Az SQL előállítása nem sikerült.");
        return result.Value;
    }
}
