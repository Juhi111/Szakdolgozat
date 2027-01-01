using System.Text;
using Google.Protobuf;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

/// <summary>A csomag parserét használja, az alkalmazás egységes hibakezelésével.</summary>
public class PostgreSqlQueryParser
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Érvényes Unicode-bemenetből PostgreSQL AST-t készít, a parserhibákat közös formátumhibává alakítva.</summary>
    public ParseResult Parse(string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ValidateInput(sql);
        return Read(() => Parser.Parse(sql));
    }

    /// <summary>Elutasítja a NUL-t és a hibás Unicode-karakterpárt, mielőtt a szöveg a natív parserhez kerülne.</summary>
    internal static void ValidateInput(string sql)
    {
        if (sql.Contains('\0')) throw new FormatException("Az SQL-szöveg NUL karaktert tartalmaz.");
        try { _ = StrictUtf8.GetByteCount(sql); }
        catch (EncoderFallbackException ex) { throw new FormatException("Az SQL-szöveg érvénytelen Unicode-karaktert tartalmaz.", ex); }
    }

    /// <summary>A parser eredményobjektumát .NET-értékké vagy érthető FormatExceptionné alakítja.</summary>
    internal static T Read<T>(Func<Result<T>> operation)
    {
        try
        {
            var result = operation();
            if (result.Error is not null) throw new FormatException(result.Error.Message);
            return result.GetValueOrThrow();
        }
        catch (InvalidProtocolBufferException ex)
        {
            throw new FormatException("A parser érvénytelen UTF-8 adatot adott vissza. Ellenőrizd a szövegliterálok bájteszképjeit.", ex);
        }
    }
}
