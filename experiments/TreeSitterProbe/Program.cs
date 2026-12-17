using System.Text.Json;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using TreeSitterProbe;

if (args.Length != 3) throw new ArgumentException("Usage: probe <native-library> <corpus.json> <results.json>");
NativeTree.Load(args[0]);
var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
var cases = JsonSerializer.Deserialize<Fixture[]>(File.ReadAllText(args[1]), options)!;
var results = new List<object>();
int baselineMatches = 0, treeMatches = 0, rejected = 0, failures = 0, replacements = 0, outcomeMismatches = 0, expectedSpans = 0, baselineSpans = 0, treeSpans = 0;
string[] invalidBodies = ["BEGIN RETURN QUERY SELECT 1;", "BEGIN RETURN QUERY SELECT 'unfinished"];
foreach (string invalid in invalidBodies)
{
    var result = SelectLocator.Locate(invalid);
    if (result.Rejection is null || result.Spans.Count != 0) throw new Exception("Syntax-error recovery must never provide replacement ranges");
}
foreach (var fixture in cases)
{
    var (body, expected) = Unmark(fixture.Body);
    string Definition(string value) => (fixture.Kind == "procedure" ? "CREATE OR REPLACE PROCEDURE public.probe(p_id integer)" :
        "CREATE OR REPLACE FUNCTION public.probe(p_id integer) RETURNS " + (fixture.Kind == "scalar" ? "integer" : "SETOF integer")) +
        " LANGUAGE plpgsql AS $probe_body$" + value + "$probe_body$;";
    // The oracle is hand-marked. PostgreSQL's native grammar independently checks fixture validity.
    Parser.ParsePlpgsqlFunctions(Definition(body)).GetValueOrThrow();
    var current = PlpgsqlRoutineDocument.Parse(Definition(body));
    var baseline = current.Selects.Select(s => new SourceSpan(s.Start, s.Length)).ToArray();
    var trial = SelectLocator.Locate(body);
    bool baselineExact = baseline.SequenceEqual(expected), trialExact = trial.Spans.SequenceEqual(expected);
    expectedSpans += expected.Count; baselineSpans += baseline.Length; treeSpans += trial.Spans.Count;
    if (fixture.ExpectedBaselineExact != baselineExact || fixture.ExpectedTreeExact != trialExact) outcomeMismatches++;
    if (baselineExact) baselineMatches++;
    if (trialExact) treeMatches++;
    if (trial.Rejection is not null) rejected++;
    var extra = trial.Spans.Except(expected).ToArray();
    var missing = expected.Except(trial.Spans).ToArray();
    // Never accept a wrong source range. Missing ranges are measured coverage gaps, not success.
    if (extra.Length != 0) failures++;
    foreach (var span in trial.Spans)
    {
        if (span.Start < 0 || span.Length <= 0 || span.Start + span.Length > body.Length) throw new Exception("Invalid range");
        if (extra.Contains(span)) continue;
        string replacement = "/* span probe */ " + body.Substring(span.Start, span.Length);
        string changed = body[..span.Start] + replacement + body[(span.Start + span.Length)..];
        Parser.ParsePlpgsqlFunctions(Definition(changed)).GetValueOrThrow();
        replacements++;
    }
    Console.WriteLine($"{fixture.Name}: current={(baselineExact ? "exact" : "gap")}, tree={(trialExact ? "exact" : "gap")}, expected={expected.Count}, tree={trial.Spans.Count}{(trial.Rejection is null ? "" : ", " + trial.Rejection)}");
    results.Add(new { fixture.Name, fixture.Source, Expected = expected, Baseline = baseline, Trial = trial.Spans,
        BaselineExact = baselineExact, TrialExact = trialExact, trial.Rejection, Missing = missing, Extra = extra,
        Queries = trial.Spans.Select(s => body.Substring(s.Start, s.Length)), CurrentNotes = current.UnsupportedReasons });
}
var summary = new { Cases = cases.Length, BaselineExactCases = baselineMatches, TreeExactCases = treeMatches,
    TreeRejectedCases = rejected, ExpectedSpans = expectedSpans, BaselineSpans = baselineSpans, TreeSpans = treeSpans,
    CasesWithWrongRanges = failures, OutcomeMismatches = outcomeMismatches, ReplacementSyntaxChecks = replacements, RejectedInvalidInputs = invalidBodies.Length };
File.WriteAllText(args[2], JsonSerializer.Serialize(new { Summary = summary, Results = results }, options) + "\n");
Console.WriteLine(JsonSerializer.Serialize(summary, options));
// Coverage is deliberately reported separately from unsafe extraction/harness failures.
return failures == 0 && outcomeMismatches == 0 ? 0 : 1;

static (string Body, IReadOnlyList<SourceSpan> Spans) Unmark(string marked)
{
    var text = new System.Text.StringBuilder();
    var spans = new List<SourceSpan>();
    int cursor = 0;
    while (true)
    {
        int open = marked.IndexOf("«q»", cursor, StringComparison.Ordinal);
        if (open < 0) { text.Append(marked[cursor..]); break; }
        text.Append(marked[cursor..open]);
        int start = text.Length, close = marked.IndexOf("«/q»", open + 3, StringComparison.Ordinal);
        if (close < 0) throw new FormatException("Unclosed source-range marker");
        text.Append(marked[(open + 3)..close]);
        spans.Add(new(start, text.Length - start));
        cursor = close + 4;
    }
    return (text.ToString(), spans);
}
internal sealed record Fixture(string Name, string Source, string Kind, string Body, bool ExpectedBaselineExact, bool ExpectedTreeExact);
