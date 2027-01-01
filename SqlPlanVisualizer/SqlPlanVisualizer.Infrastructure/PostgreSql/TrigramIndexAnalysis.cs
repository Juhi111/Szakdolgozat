using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using System.Text.RegularExpressions;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

internal static class TrigramIndexAnalysis
{
    /// <summary>Kezdő wildcardos kereséshez meglévő pg_trgm-indexjelölteket keres; DDL-t és automatikus indexkészítést nem végez.</summary>
    public static List<IndexObservation> Evaluate(DatabaseTableMetadata table, SelectStmt select,
        Func<ColumnRef, bool> matchesColumn, HashSet<string> planIndexes)
    {
        var result = new List<IndexObservation>();
        if (select.WhereClause is null)
            return result;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in (new SelectStmt { WhereClause = select.WhereClause }).Walk())
        {
            if (entry.Node is not A_Expr e || e.Kind is not (A_Expr_Kind.AexprLike or A_Expr_Kind.AexprIlike) ||
                e.Name.Count != 1 || e.Name[0].String?.Sval is not ("~~" or "~~*") ||
                e.Lexpr?.ColumnRef is not { } col || !matchesColumn(col) ||
                !RewriteAst.Text(e.Rexpr, out var pattern) || pattern.Length == 0 ||
                pattern[0] is not ('%' or '_') || pattern.Contains('\\'))
                continue;
            string name = col.Fields.Last().String.Sval;
            if (!seen.Add(name + "\0" + pattern))
                continue;
            bool usefulRun = Regex.IsMatch(pattern, @"[\p{L}\p{N}]{3}", RegexOptions.CultureInvariant);
            var candidates = table.Indexes.Where(i => i.IsUsable && i.Method is "gin" or "gist" &&
                i.Elements.Any(k => !k.Included && k.Column == name && k.OperatorClassExtension == "pg_trgm" &&
                    k.OperatorClassName == (i.Method == "gin" ? "gin_trgm_ops" : "gist_trgm_ops"))).ToList();
            string indexes = candidates.Count == 0
                ? "Nem találtunk igazolt pg_trgm operátorosztályú, használható indexet ezen a közvetlen oszlopon. A kifejezésindexek automatikus illesztése itt nem támogatott."
                : "Meglévő lehetséges trigramindex: " + string.Join(", ", candidates.Select(i => i.Name +
                    (i.Predicate is null ? "" : " (részleges: a feltétel illeszkedése nem igazolt)") +
                    (planIndexes.Contains(i.Name) ? " (a terv megnevezi; ez nem bizonyít tényleges futást)" : " (a tervben nem azonosítottuk)"))) + ".";
            result.Add(new("Részszövegkeresés és trigramindex",
                $"{e.Lexpr.Deparse().GetValueOrThrow()} {(e.Kind == A_Expr_Kind.AexprIlike ? "ILIKE" : "LIKE")} '{pattern.Replace("'", "''")}': a keresés elején helyettesítő karakter van. " +
                (usefulRun ? "A mintában van legalább három egymást követő betű vagy szám; trigramindex vizsgálata indokolt lehet. " :
                    "A mintában nincs három egymást követő betű vagy szám. Ez konzervatív előszűrés, nem a PostgreSQL trigramkinyerő algoritmusa; új index helyett először ellenőrizd a minta szelektivitását. Kinyerhető trigram nélkül teljes indexbejárás is szükséges lehet. ") +
                indexes + " " + (table.Extensions.Contains("pg_trgm") ? "A pg_trgm bővítmény telepítve van. " : "A lekért bővítménylistában nincs pg_trgm; telepítését külön kell egyeztetni. ") +
                "A GIN/GiST trigramindex részszöveges keresést is támogathat; nem kell hozzá elhagyni a kezdő %-ot vagy megváltoztatni a keresés jelentését. " +
                "Ellenőrizd a kollációt, az index feltételét és a mért tervet. Az index tárhelyet és írási többletmunkát igényel; létrehozását nem hajtjuk végre.")
            {
                RuleId = "TRIGRAM_SEARCH_CANDIDATE",
                Assessment = new()
                {
                    SourceOffset = e.Location >= 0 ? e.Location : null,
                    Evidence = [new(EvidenceSource.SqlSyntax, "Kezdő helyettesítő karakteres LIKE/ILIKE"),
                        new(EvidenceSource.DatabaseMetadata, "Használható, pg_trgm-hez tartozó indexjelöltek", candidates.Count)]
                }
            });
        }
        return result;
    }
}
