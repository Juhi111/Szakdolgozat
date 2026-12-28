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

    internal PlpgsqlSourceSpan Locate(PlpgsqlQueryCandidate candidate, IReadOnlyList<(int Start, int End)> occupied)
    {
        byte[] query = Encoding.UTF8.GetBytes(candidate.Sql);
        var tokens = Tokens;
        string first = PlpgsqlNativeParser.Scan(candidate.Sql).FirstOrDefault()?.Text ?? "";
        var matches = new List<PlpgsqlSourceSpan>();
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (candidate.Context != RoutineQueryContext.Expression && (token.Line < candidate.Line || occupied.Any(s => token.Start >= s.Start && token.Start < s.End))) continue;
            bool perform = candidate.Context == RoutineQueryContext.Perform;
            if (!token.Text.Equals(perform ? "PERFORM" : first, StringComparison.OrdinalIgnoreCase)) continue;
            if (candidate.Context == RoutineQueryContext.ReturnQuery && (i < 2 || !tokens[i - 1].Text.Equals("QUERY", StringComparison.OrdinalIgnoreCase) || !tokens[i - 2].Text.Equals("RETURN", StringComparison.OrdinalIgnoreCase) || tokens[i - 2].Line != candidate.Line)) continue;
            if (candidate.Context == RoutineQueryContext.ForQuery && (i < 1 || !tokens[i - 1].Text.Equals("IN", StringComparison.OrdinalIgnoreCase) ||
                !tokens.Take(i).Any(t => t.Line == candidate.Line && t.Text.Equals("FOR", StringComparison.OrdinalIgnoreCase)))) continue;
            int sourceStart = offsets.ToByteOffset(token.Start);
            int byteLength = query.Length + (perform ? 1 : 0);
            if (sourceStart + byteLength > source.Length) continue;
            byte[] actual = source.AsSpan(sourceStart, byteLength).ToArray();
            if (perform) actual = Encoding.UTF8.GetBytes("SELECT" + Encoding.UTF8.GetString(actual)[7..]);
            int firstDifference = -1, lastDifference = -1;
            bool valid = true;
            for (int j = 0; j < query.Length; j++)
            {
                if (query[j] == actual[j]) continue;
                if (!candidate.Into || query[j] != (byte)' ')
                {
                    valid = false;
                    break;
                }
                if (firstDifference < 0) firstDifference = j;
                lastDifference = j;
            }
            if (!valid) continue;
            int end = offsets.ToCharOffset(sourceStart + byteLength);
            string? into = null;
            if (candidate.Into)
            {
                if (firstDifference < 0)
                {
                    // A lezáró INTO részt a natív elemző levágja a lekérdezésről, nem szóközökre cseréli.
                    var tail = tokens.Skip(i + 1).SkipWhile(t => t.Start < end).TakeWhile(t => t.Text != ";").ToArray();
                    if (tail.Length < 2 || !tail[0].Text.Equals("INTO", StringComparison.OrdinalIgnoreCase)) continue;
                    into = body[tail[0].Start..tail[^1].End];
                    end = tail[^1].End;
                }
                else
                {
                    into = Encoding.UTF8.GetString(actual.AsSpan(firstDifference, lastDifference - firstDifference + 1));
                    if (!into.StartsWith("INTO", StringComparison.OrdinalIgnoreCase)) continue;
                    // Az INTO és célja között a libpg_query által lecserélt minden bájtnak szóköznek kell lennie a lekérdezésben.
                    if (query.AsSpan(firstDifference, lastDifference - firstDifference + 1).ContainsAnyExcept((byte)' ')) continue;
                }
            }
            if (occupied.Any(s => token.Start < s.End && end > s.Start)) continue;
            matches.Add(new(token.Start, end, into));
        }
        // Az utasítások forrássorrendben következnek; az egy sorban ismétlődő azonos utasításokat egyenként használjuk fel.
        if (matches.Count == 0) throw new InvalidOperationException("Az SQL pontos helye nem azonosítható; az automatikus visszaillesztés kihagyva.");
        // A natív JSON-fában a deklarációk kifejezései megelőzik az utasítások törzsét. A sorpozíciók
        // vizsgálata előtt a teljes törzsben megszámoljuk a pontos egyezéseket; az ismétlődő skalár
        // kifejezések tulajdonosa nem határozható meg biztonságosan a bejárás sorrendjéből.
        if (candidate.Context == RoutineQueryContext.Expression && matches.Count > 1)
            throw new InvalidOperationException("A kifejezés többször szerepel a rutinban; a pontos helye nem egyértelmű, ezért változatlan maradt.");
        int firstLine = tokens.First(t => t.Start == matches[0].Start).Line;
        if (firstLine != candidate.Line && candidate.Context is not RoutineQueryContext.ReturnQuery and not RoutineQueryContext.ForQuery)
        {
            int index = 0;
            while (tokens[index].Start != matches[0].Start) index++;
            bool expressionAfterKeyword = candidate.Context == RoutineQueryContext.Expression && FollowsExpressionKeyword(index);
            if (!expressionAfterKeyword) throw new InvalidOperationException("Az SQL sorpozíciója nem egyezik a PL/pgSQL fával.");
        }
        return matches[0];

        bool FollowsExpressionKeyword(int index) => index > 0 && tokens[index - 1].Line == candidate.Line &&
            new[] { "IF", "ELSIF", "WHILE", "RETURN", "WHEN", ":=", "=", "DEFAULT" }.Contains(tokens[index - 1].Text, StringComparer.OrdinalIgnoreCase);
    }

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
