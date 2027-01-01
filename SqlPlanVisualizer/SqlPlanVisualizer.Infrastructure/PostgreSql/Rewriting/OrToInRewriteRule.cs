using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Azonos oszlop literálos egyenlőségeinek OR-láncát alakítja IN-listává.</summary>
public sealed class OrToInRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "OR_TO_IN_REWRITE";
    protected override string Title => "Azonos oszlop egyenlőségeinek összevonása IN-listába";
    protected override string Explanation => "Az OR minden ága ugyanazt az oszlopot hasonlította homogén literálokhoz. Az IN-lista tömörebben fejezi ki ezt; a PostgreSQL terve ettől még változatlan lehet.";
    protected override string Preconditions => "Csak egyszerű oszlop és azonos fajtájú egész vagy szöveg literálok. NULL, függvény, cast, eltérő oszlop, vegyes literáltípus és összetett OR-ág esetén nincs átírás.";
    /// <summary>Csak ugyanazon közvetlen oszlop homogén, nem NULL konstansokhoz hasonlítását vonja össze.</summary>
    protected override Node? Rewrite(Node predicate)
    {
        if (!ListPredicatePattern.OrEquals(predicate, out var column, out var values))
            return null;
        return PgAst.In(column.Clone(), values.Select(n => n.Clone()).ToArray()).AsNode();
    }
}
