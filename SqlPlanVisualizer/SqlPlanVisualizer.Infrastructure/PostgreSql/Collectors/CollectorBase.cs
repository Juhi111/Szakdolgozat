using PgSqlParser;
using Google.Protobuf;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    public abstract class CollectorBase<TNode> : ISqlAstCollector where TNode : class, IMessage
    {
        public void Collect(NodeVisit entry, SqlStatementSummary summary)
        {
            ArgumentNullException.ThrowIfNull(summary);

            if (entry.Node is not TNode node)
                return;

            CollectNode(node, entry, summary);
        }

        protected abstract void CollectNode(TNode node, NodeVisit context, SqlStatementSummary summary);
    }
}
