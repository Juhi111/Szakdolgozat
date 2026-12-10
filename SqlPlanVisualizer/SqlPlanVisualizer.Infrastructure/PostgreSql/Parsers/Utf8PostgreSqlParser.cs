using System.Runtime.InteropServices;
using System.Text;
using Google.Protobuf;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

/// <summary>
/// A pgsqlparser 1.0.0 Windows alatt ANSI-ként adja át a Parse szöveges paraméterét, miközben
/// a libpg_query protobuf-szövegei és forráspozíciói UTF-8-at használnak. A natív könyvtárat
/// és a protobuf-modellt megtartjuk, de az átadásnál kifejezetten UTF-8-at használunk.
/// </summary>
internal static class Utf8PostgreSqlParser
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static ParseResult Parse(string sql)
    {
        // A natív bemenetet NUL zárja le. Nem dolgozunk fel észrevétlenül csak egy részletet, és nem cserélünk hibás szöveget.
        if (sql.Contains('\0')) throw new FormatException("Az SQL-szöveg NUL karaktert tartalmaz; a teljes szöveg nem dolgozható fel.");
        try { _ = StrictUtf8.GetByteCount(sql); }
        catch (EncoderFallbackException ex) { throw new FormatException("Az SQL-szöveg érvénytelen Unicode-karaktert tartalmaz.", ex); }

        var result = ParseNative(sql, 0);
        try
        {
            if (result.Error != IntPtr.Zero)
            {
                // A PgQueryError első mezője a char* message, szintén UTF-8 kódolással.
                string? message = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(result.Error));
                throw new FormatException(message ?? "A PostgreSQL parser nem tudta feldolgozni az SQL-szöveget.");
            }
            int length = checked((int)result.Tree.Length);
            var bytes = new byte[length];
            Marshal.Copy(result.Tree.Data, bytes, 0, length);
            try { return ParseResult.Parser.ParseFrom(bytes); }
            catch (InvalidProtocolBufferException ex)
            {
                // Az E'\xFF' érvényes Unicode-forrásból is létrehozhat nem UTF-8 kódolású SQL-literált.
                throw new FormatException("A parser érvénytelen UTF-8 adatot adott vissza. Ellenőrizd a szövegliterálok bájteszképjeit és az SQL forrását.", ex);
            }
        }
        finally { FreeNative(result); }
    }

    // A pgsqlparser 1.0.0 csomag libpg_query ABI-ja: size_t + char*, majd két char* mező.
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeProtobuf { public nuint Length; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeParseResult { public NativeProtobuf Tree; public IntPtr Stderr; public IntPtr Error; }

    [DllImport("libpg_query", EntryPoint = "pg_query_parse_protobuf_opts", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern NativeParseResult ParseNative([MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int options);
    [DllImport("libpg_query", EntryPoint = "pg_query_free_protobuf_parse_result", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void FreeNative(NativeParseResult result);
}
