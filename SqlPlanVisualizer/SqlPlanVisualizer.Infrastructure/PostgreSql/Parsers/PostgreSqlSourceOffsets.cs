using System.Text;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

/// <summary>A natív UTF-8 bájtpozíciókat csak a .NET-szöveg és a felület határán alakítja át. Az AST-pozíciók változatlanok.</summary>
public static class PostgreSqlSourceOffsets
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static bool TryGetCharacterOffset(string sql, int byteOffset, out int characterOffset)
    {
        characterOffset = 0;
        if (sql is null || byteOffset < 0) return false;
        try
        {
            byte[] bytes = StrictUtf8.GetBytes(sql);
            if (byteOffset > bytes.Length) return false;
            characterOffset = StrictUtf8.GetCharCount(bytes, 0, byteOffset);
            return true;
        }
        catch (ArgumentException) { return false; } // Érvénytelen Unicode vagy UTF-8 karakter belsejére mutató pozíció.
    }

    internal static bool TryGetStatementRange(string sql, int byteStart, int byteLength, out int characterStart, out int characterLength)
    {
        characterStart = characterLength = 0;
        try
        {
            byte[] bytes = StrictUtf8.GetBytes(sql);
            if (byteStart < 0 || byteStart > bytes.Length || byteLength < 0 || byteLength > bytes.Length - byteStart) return false;
            // A libpg_query az utolsó, a dokumentum végéig tartó utasítás hosszát nullával jelöli.
            if (byteLength == 0) byteLength = bytes.Length - byteStart;
            characterStart = StrictUtf8.GetCharCount(bytes, 0, byteStart);
            characterLength = StrictUtf8.GetCharCount(bytes, byteStart, byteLength);
            return true;
        }
        catch (ArgumentException) { return false; }
    }
}
