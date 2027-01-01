using SqlPlanVisualizer.Core.Models.Occurrences;
using System.Collections.Generic;
using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A szűrésben közvetlen oszlopra alkalmazott típuskonverziókat gyűjti.</summary>
    public class CastOnColumnCollector : CollectorBase<TypeCast>
    {
        private readonly AstContextResolver contextResolver = new();

        /// <summary>Az oszlop és céltípus mellett külön jelöli az egyszerű DATE/TEXT konverziókat.</summary>
        protected override void CollectNode(TypeCast typeCast, NodeVisit context, SqlStatementSummary summary)
        {
            AstClause clause = contextResolver.GetClause(context);

            if (clause != AstClause.Where &&
                clause != AstClause.JoinOn)
            {
                return;
            }

            var column = typeCast.Arg?.ColumnRef;

            if (column is null)
                return;

            if (!AstColumnReferenceReader.TryRead(column, out string columnName, out string? qualifier))
                return;

            if (!TryReadTargetTypeName(typeCast, out string targetTypeName))
                return;

            summary.CastOnColumnOccurrences.Add(
                new CastOnColumnOccurrence
                {
                    ColumnName = columnName,
                    Qualifier = qualifier,
                    TargetTypeName = targetTypeName,
                    IsDateCast = (targetTypeName == "date" || targetTypeName == "pg_catalog.date") && typeCast.TypeName.ArrayBounds.Count == 0 && !typeCast.TypeName.PctType && !typeCast.TypeName.Setof,
                    SourceOffset = typeCast.Location >= 0 ? typeCast.Location : null,
                    IsTextCast = (targetTypeName == "text" || targetTypeName == "pg_catalog.text") && typeCast.TypeName.ArrayBounds.Count == 0 && !typeCast.TypeName.PctType && !typeCast.TypeName.Setof,
                }
            );
        }

        /// <summary>A céltípus névrészeit ponttal egyesíti; hiányos vagy nem névként tárolt mezőnél nem találgat.</summary>
        private static bool TryReadTargetTypeName(TypeCast typeCast, out string targetTypeName)
        {
            targetTypeName = string.Empty;

            var typeName = typeCast.TypeName;

            if (typeName is null || typeName.Names.Count == 0)
                return false;

            var parts = new List<string>();

            foreach (var name in typeName.Names)
            {
                if (name.String is null)
                    return false;

                parts.Add(name.String.Sval);
            }
            targetTypeName = string.Join(".", parts);
            return true;
        }
    }
}
