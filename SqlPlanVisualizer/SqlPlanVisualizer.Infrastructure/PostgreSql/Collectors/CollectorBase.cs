using PgSqlParser;
using Google.Protobuf;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>Csak a kiválasztott AST-csomóponttípust adja tovább a konkrét előfordulásgyűjtőnek.</summary>
    public abstract class CollectorBase<TNode> : ISqlAstCollector where TNode : class, IMessage
    {
        /// <summary>A típusellenőrzés után ugyanabba az utasítás-összefoglalóba gyűjt tovább; az idegen csomópontokat kihagyja.</summary>
        public void Collect(NodeVisit entry, SqlStatementSummary summary)
        {
            ArgumentNullException.ThrowIfNull(summary);

            if (entry.Node is not TNode node)
                return;

            CollectNode(node, entry, summary);
        }

        /// <summary>A konkrét felismerő a támogatott mintát a kapott summary megfelelő előforduláslistájába írja.</summary>
        protected abstract void CollectNode(TNode node, NodeVisit context, SqlStatementSummary summary);
    }
}
