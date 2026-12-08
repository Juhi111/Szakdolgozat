using System.Text;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

/// <summary>Converts native UTF-8 byte positions only at a .NET string/UI boundary. AST locations stay unchanged.</summary>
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
        catch (ArgumentException) { return false; } // Invalid Unicode or a position inside a UTF-8 character.
    }

    internal static bool TryGetStatementRange(string sql, int byteStart, int byteLength, out int characterStart, out int characterLength)
    {
        characterStart = characterLength = 0;
        try
        {
            byte[] bytes = StrictUtf8.GetBytes(sql);
            if (byteStart < 0 || byteStart > bytes.Length || byteLength < 0 || byteLength > bytes.Length - byteStart) return false;
            // libpg_query uses zero length for the final statement, which extends to the end of the document.
            if (byteLength == 0) byteLength = bytes.Length - byteStart;
            characterStart = StrictUtf8.GetCharCount(bytes, 0, byteStart);
            characterLength = StrictUtf8.GetCharCount(bytes, byteStart, byteLength);
            return true;
        }
        catch (ArgumentException) { return false; }
    }
}
