using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;

namespace SqlPlanVisualizer.Desktop.Controls;

/// <summary>A kijelölt csomópontot magyarázza el, és nem keres hozzá feltételezett párt a másik tervben.</summary>
internal static class PlanNodeDetailsBuilder
{
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(23, 29, 45));
    static PlanNodeDetailsBuilder() => Ink.Freeze();
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");
    private static string Rows(double? value) => value is double n && double.IsFinite(n) ? n.ToString("#,0.###", Hu) : "nincs adat";
    private static TextBlock Text(string text, bool heading = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Ink,
        FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
        Margin = new Thickness(0, heading ? 10 : 4, 0, 4)
    };

    /// <summary>A művelet általános leírásából, saját találataiból és mérési mezőiből építi fel a részletpanelt.</summary>
    public static void Fill(StackPanel target, CombinedAnalysisResult result, PlanNode node, bool compact = false)
    {
        target.Children.Clear();
        var guide = PlanOperatorGuide.For(node.NodeType);
        Panel sections = compact ? new UniformGrid { Columns = 3 } : new StackPanel();
        void Section(string title, string body)
        {
            var section = new StackPanel { Margin = new Thickness(0, 0, compact ? 16 : 0, 0) };
            section.Children.Add(Text(title, true));
            section.Children.Add(Text(body));
            sections.Children.Add(section);
        }
        Section("Mit csinál?", guide.What);
        Section("Mikor jó?", guide.WhenGood);
        Section("Mikor lehet lassú?", guide.WhenSlow);
        target.Children.Add(sections);

        var findings = result.PlanFindings.Where(f => ReferenceEquals(f.Node, node)).ToArray();
        // A tervpár mellett a találatok részletei nem szoríthatják össze a gráfot már kijelöléskor.
        var findingDetails = compact ? new StackPanel() : target;
        if (findings.Length > 0) findingDetails.Children.Add(Text("Amit ebben a tervben találtunk", true));
        foreach (var finding in findings)
        {
            findingDetails.Children.Add(Text(finding.Title, true));
            findingDetails.Children.Add(Text(finding.Brief));
            findingDetails.Children.Add(Text(finding.NextStep));
            findingDetails.Children.Add(new KnowledgeLinkButton { RuleId = finding.RuleId });
        }
        var linked = result.CombinedFindings.Where(f => ReferenceEquals(f.RelatedPlanFinding.Node, node)).ToArray();
        if (linked.Length > 0) findingDetails.Children.Add(Text("Kapcsolat az SQL-lel", true));
        foreach (var finding in linked)
        {
            findingDetails.Children.Add(Text(finding.Title, true));
            findingDetails.Children.Add(Text(finding.Brief));
            findingDetails.Children.Add(Text(finding.NextStep));
        }

        var rowHelp = new StackPanel();
        rowHelp.Children.Add(Text(PlanOperatorGuide.RowMeaning(node.NodeType)));
        rowHelp.Children.Add(Text($"Becsült sorszám ennél a lépésnél: {Rows(node.PlanRows)}."));
        if (node.ActualLoops == 0)
            rowHelp.Children.Add(Text("Ez a lépés ebben a futásban nem futott le."));
        else if (node.ActualRows is double actual && double.IsFinite(actual))
            rowHelp.Children.Add(Text($"Mért sorszám egy végrehajtásra: {Rows(actual)}. Végrehajtások száma: {Rows(node.ActualLoops)}."));
        else
            rowHelp.Children.Add(Text("Mért sorszám még nincs. Ezt futtatással lekért tervből tudjuk megmutatni."));
        var more = new Expander { Header = "Mit jelentenek itt a sorszámok?", Foreground = Ink, Margin = new Thickness(0, 10, 0, 0) };
        if (compact && (findings.Length > 0 || linked.Length > 0))
        {
            findingDetails.Children.Add(Text("Mit jelentenek itt a sorszámok?", true));
            findingDetails.Children.Add(rowHelp);
            more.Header = "Tervmegfigyelések és sorszámok";
            more.Content = findingDetails;
        }
        else more.Content = rowHelp;
        target.Children.Add(more);

        if (compact) return;
        var raw = new StackPanel();
        raw.Children.Add(Text($"Végrehajtások száma: {Rows(node.ActualLoops)}"));
        raw.Children.Add(Text(node.ActualTotalTime is double time && double.IsFinite(time) ? $"Átlagos idő: {time.ToString("N3", Hu)} ms" : "Átlagos idő: nincs adat"));
        raw.Children.Add(Text($"Becsült költség: {Rows(node.TotalCost)}"));
        raw.Children.Add(Text("Az idő az alatta futó lépéseket is tartalmazza. A becsült költség nem időadat."));
        foreach (var property in node.AdditionalProperties.OrderBy(p => p.Key))
            raw.Children.Add(Text(property.Key + ": " + property.Value));
        target.Children.Add(new Expander { Header = "Részletes EXPLAIN-adatok", Content = raw, Foreground = Ink, Margin = new Thickness(0, 10, 0, 0) });
    }
}
