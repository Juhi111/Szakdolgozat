using System.Text;
using PgSqlParser.Utils;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

internal sealed record PlpgsqlQueryCandidate(string Sql, RoutineQueryContext Context, int Line, bool Into);
internal sealed record PlpgsqlSourceSpan(int Start, int End, string? Into);
/// <summary>A rutintörzs változatlan forrása és egyszer előállított karakter/bájt pozíciói.</summary>
internal sealed class PlpgsqlSourceText(string body)
{
    private readonly byte[] source = Encoding.UTF8.GetBytes(body);
    private readonly Utf8OffsetMapper offsets = new(body);
    internal IReadOnlyList<PlpgsqlNativeParser.Token> Tokens { get; } = PlpgsqlNativeParser.Scan(body);

    /// <summary>A parserből kapott lekérdezést tokenhatáron és megfelelő PL/pgSQL-környezetben keresi; átfedő találatot elutasít.</summary>
    internal PlpgsqlSourceSpan Locate(PlpgsqlQueryCandidate candidate, IReadOnlyList<(int Start, int End)> occupied)
    {
        byte[] query = Encoding.UTF8.GetBytes(candidate.Sql);
        string first = PlpgsqlNativeParser.Scan(candidate.Sql).FirstOrDefault()?.Text ?? "";
        var matches = new List<PlpgsqlSourceSpan>();
        for (int i = 0; i < Tokens.Count; i++)
        {
            var token = Tokens[i];
            if (candidate.Context != RoutineQueryContext.Expression &&
                (token.Line < candidate.Line || occupied.Any(s => token.Start >= s.Start && token.Start < s.End))) continue;
            if (!MatchesContext(candidate, i, first)) continue;
            var span = MatchSource(candidate, query, i);
            if (span is null || occupied.Any(s => span.Start < s.End && span.End > s.Start)) continue;
            matches.Add(span);
        }
        if (matches.Count == 0)
            throw new InvalidOperationException("Az SQL pontos helye nem azonosítható; az automatikus visszaillesztés kihagyva.");
        // A deklarációk bejárási sorrendje nem forrássorrend: ismétlődő skalárkifejezésnél nem választunk önkényesen.
        if (candidate.Context == RoutineQueryContext.Expression && matches.Count > 1)
            throw new InvalidOperationException("A kifejezés többször szerepel a rutinban; a pontos helye nem egyértelmű, ezért változatlan maradt.");
        // Az utasítások forrássorrendben következnek, így az azonos utasítások első szabad előfordulását használjuk.
        VerifySourceLine(candidate, matches[0].Start);
        return matches[0];
    }

    /// <summary>Azonos SQL-szövegek közül a RETURN QUERY, FOR vagy más környezeti kulcsszavakkal választ.</summary>
    private bool MatchesContext(PlpgsqlQueryCandidate candidate, int index, string first)
    {
        string expected = candidate.Context == RoutineQueryContext.Perform ? "PERFORM" : first;
        if (!Tokens[index].Text.Equals(expected, StringComparison.OrdinalIgnoreCase)) return false;
        return candidate.Context switch
        {
            RoutineQueryContext.ReturnQuery => index >= 2 &&
                Tokens[index - 1].Text.Equals("QUERY", StringComparison.OrdinalIgnoreCase) &&
                Tokens[index - 2].Text.Equals("RETURN", StringComparison.OrdinalIgnoreCase) && Tokens[index - 2].Line == candidate.Line,
            RoutineQueryContext.ForQuery => index >= 1 && Tokens[index - 1].Text.Equals("IN", StringComparison.OrdinalIgnoreCase) &&
                Tokens.Take(index).Any(t => t.Line == candidate.Line && t.Text.Equals("FOR", StringComparison.OrdinalIgnoreCase)),
            _ => true
        };
    }

    /// <summary>A natív parser SELECT/PERFORM és INTO normalizálását figyelembe véve állítja vissza a forrástartományt.</summary>
    private PlpgsqlSourceSpan? MatchSource(PlpgsqlQueryCandidate candidate, byte[] query, int tokenIndex)
    {
        var token = Tokens[tokenIndex];
        bool perform = candidate.Context == RoutineQueryContext.Perform;
        int sourceStart = offsets.ToByteOffset(token.Start);
        int byteLength = query.Length + (perform ? 1 : 0);
        if (sourceStart + byteLength > source.Length) return null;
        byte[] actual = source.AsSpan(sourceStart, byteLength).ToArray();
        if (perform) actual = Encoding.UTF8.GetBytes("SELECT" + Encoding.UTF8.GetString(actual)[7..]);
        if (!MatchQueryBytes(query, actual, candidate.Into, out int firstDifference, out int lastDifference)) return null;

        int end = offsets.ToCharOffset(sourceStart + byteLength);
        string? into = null;
        if (candidate.Into)
        {
            if (firstDifference < 0)
            {
                // A lezáró INTO részt a natív elemző levágja, nem szóközökre cseréli.
                var tail = Tokens.Skip(tokenIndex + 1).SkipWhile(t => t.Start < end).TakeWhile(t => t.Text != ";").ToArray();
                if (tail.Length < 2 || !tail[0].Text.Equals("INTO", StringComparison.OrdinalIgnoreCase)) return null;
                into = body[tail[0].Start..tail[^1].End];
                end = tail[^1].End;
            }
            else
            {
                int length = lastDifference - firstDifference + 1;
                into = Encoding.UTF8.GetString(actual.AsSpan(firstDifference, length));
                if (!into.StartsWith("INTO", StringComparison.OrdinalIgnoreCase)) return null;
                // Az egész INTO-résznek szóközökre cserélve kell szerepelnie a natív lekérdezésben.
                if (query.AsSpan(firstDifference, length).ContainsAnyExcept((byte)' ')) return null;
            }
        }
        return new(token.Start, end, into);
    }

    /// <summary>UTF-8 bájtokon illeszt; csak az INTO helyén megengedett, parser által szóközre cserélt eltérést fogadja el.</summary>
    private static bool MatchQueryBytes(byte[] query, byte[] actual, bool allowInto, out int firstDifference, out int lastDifference)
    {
        firstDifference = lastDifference = -1;
        for (int i = 0; i < query.Length; i++)
        {
            if (query[i] == actual[i]) continue;
            if (!allowInto || query[i] != (byte)' ') return false;
            if (firstDifference < 0) firstDifference = i;
            lastDifference = i;
        }
        return true;
    }

    /// <summary>A parser sorszámával is ellenőrzi a találatot, a több sorba tördelt bevezető kulcsszavakat megengedve.</summary>
    private void VerifySourceLine(PlpgsqlQueryCandidate candidate, int start)
    {
        int index = 0;
        while (Tokens[index].Start != start) index++;
        if (Tokens[index].Line == candidate.Line || candidate.Context is RoutineQueryContext.ReturnQuery or RoutineQueryContext.ForQuery) return;
        bool expressionAfterKeyword = candidate.Context == RoutineQueryContext.Expression && index > 0 && Tokens[index - 1].Line == candidate.Line &&
            Tokens[index - 1].Text.ToUpperInvariant() is "IF" or "ELSIF" or "WHILE" or "RETURN" or "WHEN" or ":=" or "=" or "DEFAULT";
        if (!expressionAfterKeyword) throw new InvalidOperationException("Az SQL sorpozíciója nem egyezik a PL/pgSQL fával.");
    }

    /// <summary>Tokenenként követi a zárójeleket, és megadja a bennük kezdődő SELECT/WITH karaktertartományait.</summary>
    internal static IReadOnlyList<PlpgsqlSourceSpan> ParenthesizedSelects(string sql)
    {
        var tokens = PlpgsqlNativeParser.Scan(sql);
        var openings = new Stack<int>();
        var result = new List<PlpgsqlSourceSpan>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text == "(") openings.Push(i);
            else if (tokens[i].Text == ")" && openings.TryPop(out int opening) && opening + 1 < i &&
                (tokens[opening + 1].Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase) || tokens[opening + 1].Text.Equals("WITH", StringComparison.OrdinalIgnoreCase)))
                result.Add(new(tokens[opening + 1].Start, tokens[i - 1].End, null));
        }
        return result;
    }

}
