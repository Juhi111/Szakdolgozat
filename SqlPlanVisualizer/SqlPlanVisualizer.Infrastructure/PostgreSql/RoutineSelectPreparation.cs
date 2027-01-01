using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Csak a kiválasztott SELECT bemeneti paramétereit köti SQL-konstansokhoz; rutint nem hív.</summary>
internal static class RoutineSelectPreparation
{
    /// <summary>Kiszűri azokat az alias- és kimenetnév-ütközéseket, amelyeknél a paraméter szöveges neve félreérthető.</summary>
    internal static string ProjectionConflictReason(string sql, IReadOnlyList<string> names, string? parameterQualifier = null)
    {
        if (names.Count == 0 && parameterQualifier is null) return "";
        bool conflict = false;
        foreach (var entry in (new PostgreSqlQueryParser().Parse(sql)).Walk())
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
            if (select is null) continue;
            if (names.Count > 0 && SqlOutputColumns.Read(select).Any(column =>
                column.IsStar || column.Name is null || names.Contains(column.Name))) conflict = true;
        }
        return conflict ? "Egy paraméterhivatkozás oszlopnévvel vagy táblanévvel is összekeverhető. Használj egyértelmű paraméterhivatkozást és eltérő táblanevet vagy aliast." : "";
    }

    /// <summary>Csak a támogatott beépített skalártípusokat fogadja el tesztparaméterként; tömböt és egyedi típust nem.</summary>
    internal static bool TryReadType(string sqlType, out PgSqlParser.TypeName type)
    {
        type = null!;
        try
        {
            PostgreSqlQueryParser.ValidateInput(sqlType);
            var parsedType = PostgreSqlQueryParser.Read(() => Parser.ParseTypeName(sqlType));
            if (parsedType.ArrayBounds.Count > 0) return false;
            var names = parsedType.Names.Select(n => n.String?.Sval).ToArray();
            if (names.Length is not (1 or 2) || names.Length == 2 && names[0] != "pg_catalog") return false;
            if (names[^1] is not ("int2" or "int4" or "int8" or "numeric" or "float4" or "float8" or "text" or "varchar" or "bpchar" or "bool" or "date" or "timestamp" or "timestamptz" or "uuid")) return false;
            type = parsedType.Clone();
            return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { return false; }
    }

    /// <summary>A megadott értékeket SQL-literálként feldolgozza, majd a paraméter deklarált típusára alakítja az AST-ben.</summary>
    internal static IReadOnlyList<Node> ReadValues(IReadOnlyList<RoutineInputParameter> parameters, IReadOnlyList<string> values)
    {
        if (values.Count != parameters.Count) throw new ArgumentException("Minden bemeneti paraméterhez adj meg tesztértéket.");
        var result = new List<Node>();
        for (int i = 0; i < parameters.Count; i++)
        {
            if (!TryReadType(parameters[i].SqlType, out var type))
                throw new ArgumentException($"A(z) {parameters[i].Name} paraméter típusa még nem használható önálló SELECT-méréshez.");
            if (string.IsNullOrWhiteSpace(values[i])) throw new ArgumentException($"Add meg a(z) {parameters[i].Name} paraméter értékét.");
            PostgreSqlQueryParser.ValidateInput(values[i]);
            var value = PostgreSqlQueryParser.Read(() => Parser.ParseExpression(values[i]));
            if (value.AConst is null)
                throw new ArgumentException("Tesztértékként egyetlen szám, idézőjeles szöveg vagy dátum, logikai érték vagy NULL adható meg.");
            result.Add(new() { TypeCast = new() { Arg = value, TypeName = type } });
        }
        return result;
    }

    /// <summary>A mérési SQL-ben AST-cserével helyettesíti a paramétereket; ismeretlen változót nem hagy a lekérdezésben.</summary>
    internal static string Bind(string sql, IReadOnlyDictionary<int, int> bindings, IReadOnlyList<Node> values)
    {
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        parsed.Rewrite(visit =>
        {
            if (visit.Node is not ParamRef parameter) return NodeEdit.Keep;
            if (!bindings.TryGetValue(parameter.Number, out int index) || index < 0 || index >= values.Count)
                throw new InvalidOperationException("A SELECT helyi változót vagy futás közben keletkező értéket használ; önállóan nem mérhető.");
            return NodeEdit.ReplaceWith(values[index].Clone());
        });
        string result = RoutineSqlPreparation.Deparse(parsed);
        new ExplainQueryValidator().Validate(result);
        return result;
    }

    /// <summary>Megkeresi a bemenethez nem rendelt paraméterhivatkozást, amely önálló mérésben nem értelmezhető.</summary>
    internal static string BindingBlockReason(string sql, IReadOnlyDictionary<int, int> bindings)
    {
        foreach (var entry in (new PostgreSqlQueryParser().Parse(sql)).Walk())
        {
            if (entry.Node is ParamRef parameter && !bindings.ContainsKey(parameter.Number))
                return "A SELECT helyi változót, rekordmezőt vagy módosítható paramétert használ. Az értéke csak a rutin futása közben derül ki.";
        }
        return "";
    }
}
