using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Analysis;

public static class RewriteMetadataEvaluator
{
    /// <summary>Az oszlop igazolt beépített típusát veti össze a szabály igényével; az ismeretlen típus nem jelent teljesült feltételt.</summary>
    public static RewriteMetadataCheck Evaluate(RewriteTypeRequirement requirement, DatabaseColumnMetadata? column)
    {
        if (requirement == RewriteTypeRequirement.Timestamp && (column is null || column.IsDomain || column.TypeSchema != "pg_catalog"))
            return new(MetadataCheckStatus.Failed, "Ehhez a dátumos átíráshoz igazolt, időzóna nélküli timestamp oszlop szükséges. Ismeretlen típusnál nem futtatjuk a javaslatot.", column);
        if (column is null)
            return RewriteMetadataCheck.NotChecked("Az oszlop nem található, vagy nincs hozzá olvasási jogosultság.");
        if (column.IsDomain || column.TypeSchema != "pg_catalog")
            return new(MetadataCheckStatus.Unknown, "Domain vagy egyéni típus: az alkalmazhatóság külön ellenőrzést igényel.", column);
        bool supported = requirement switch
        {
            RewriteTypeRequirement.Timestamp => column.TypeName == "timestamp",
            RewriteTypeRequirement.DateOrTimestamp => column.TypeName is "date" or "timestamp",
            RewriteTypeRequirement.DateTimestampOrTimestampTz => column.TypeName is "date" or "timestamp" or "timestamptz",
            RewriteTypeRequirement.IntegerOrNumeric => column.TypeName is "int2" or "int4" or "int8" or "numeric",
            RewriteTypeRequirement.Boolean => column.TypeName == "bool",
            RewriteTypeRequirement.Integer => column.TypeName is "int2" or "int4" or "int8",
            RewriteTypeRequirement.Text => column.TypeName is "text" or "varchar",
            _ => false
        };
        return new(supported ? MetadataCheckStatus.Passed : MetadataCheckStatus.Failed,
            supported ? "A típusfeltétel teljesül. A túlcsordulás, kolláció és egyéb előfeltételek nincsenek igazolva." :
            "A típusfeltétel nem teljesül. Ezt az alternatívát nem futtatjuk; válassz másik javaslatot vagy ellenőrizd újra a metaadatokat.", column);
    }
}
