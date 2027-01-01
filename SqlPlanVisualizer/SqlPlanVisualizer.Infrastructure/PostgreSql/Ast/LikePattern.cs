using System.Text;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

internal sealed record LikePattern(string Pattern, string Literal, bool HasWildcard, bool HasLeadingWildcard)
{
    /// <summary>A LIKE-literál és opcionális ESCAPE alapján különíti el a valódi helyettesítő karaktert az escape-elt szövegtől.</summary>
    internal static LikePattern? Read(Node? operand)
    {
        string escape = "\\";
        if (operand?.FuncCall is { } function)
        {
            if (function.Funcname.Count != 2 || function.Funcname[0].String?.Sval != "pg_catalog" ||
                RewriteAst.GetFunctionName(function) != "like_escape" || function.Args.Count != 2 ||
                !RewriteAst.Text(function.Args[1], out escape)) return null;
            operand = function.Args[0];
        }
        if (!RewriteAst.Text(operand, out string pattern)) return null;
        var escapes = escape.EnumerateRunes().ToArray();
        if (escapes.Length > 1) return null;
        var runes = pattern.EnumerateRunes().ToArray();
        var literal = new StringBuilder();
        bool wildcard = false, leading = false;
        for (int i = 0; i < runes.Length; i++)
        {
            if (escapes.Length == 1 && runes[i] == escapes[0])
            {
                if (++i == runes.Length) return null;
            }
            else if (runes[i].Value is '%' or '_')
            {
                wildcard = true;
                leading |= i == 0;
            }
            literal.Append(runes[i]);
        }
        return new(pattern, literal.ToString(), wildcard, leading);
    }
}
