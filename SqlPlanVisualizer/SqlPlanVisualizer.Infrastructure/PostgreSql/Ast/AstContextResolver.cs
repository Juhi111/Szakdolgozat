using Google.Protobuf;
using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

/// <summary>A csomag szülői láncát az alkalmazás lekérdezésrész-kategóriáira képezi.</summary>
public class AstContextResolver
{
    public SelectStmt? FindSelectContext(NodeVisit context) => context.Node as SelectStmt ?? context.FindAncestor<SelectStmt>();

    /// <summary>Az AST-ősök alapján megadja, hogy a csomópont a legközelebbi SELECT melyik tagmondatához tartozik.</summary>
    public AstClause GetClause(NodeVisit context)
    {
        if (context.Node is SelectStmt) return AstClause.Unknown;
        IMessage child = context.Node;
        bool joinOn = false;
        foreach (var parent in context.Ancestors)
        {
            if (parent is JoinExpr join && Same(join.Quals, child)) joinOn = true;
            if (parent is SelectStmt select)
            {
                if (select.TargetList.Any(n => Same(n, child))) return AstClause.SelectList;
                if (select.FromClause.Any(n => Same(n, child))) return joinOn ? AstClause.JoinOn : AstClause.From;
                if (Same(select.WhereClause, child)) return AstClause.Where;
                if (Same(select.HavingClause, child)) return AstClause.Having;
                if (select.GroupClause.Any(n => Same(n, child))) return AstClause.GroupBy;
                if (select.SortClause.Any(n => Same(n, child))) return AstClause.OrderBy;
                if (select.DistinctClause.Any(n => Same(n, child))) return AstClause.DistinctOn;
                if (Same(select.LimitCount, child)) return AstClause.Limit;
                if (Same(select.LimitOffset, child)) return AstClause.Offset;
                if (select.WindowClause.Any(n => Same(n, child))) return AstClause.Window;
                return AstClause.Unknown;
            }
            child = parent;
        }
        return AstClause.Unknown;
    }

    private static bool Same(Node? node, IMessage child) => node is not null && ReferenceEquals(node.Unwrap(), child);
}
