using System.Runtime.InteropServices;
using System.Text;
using Google.Protobuf;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

/// <summary>
/// pgsqlparser 1.0.0 marshals Parse's string argument as ANSI on Windows, although
/// libpg_query's protobuf strings and source locations use UTF-8. Keep the same
/// native library and protobuf model, but specify UTF-8 at this boundary.
/// </summary>
internal static class Utf8PostgreSqlParser
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static ParseResult Parse(string sql)
    {
        // Native input is NUL-terminated. Never silently parse only a prefix or replace invalid text.
        if (sql.Contains('\0')) throw new FormatException("Az SQL-szöveg NUL karaktert tartalmaz; a teljes szöveg nem dolgozható fel.");
        try { _ = StrictUtf8.GetByteCount(sql); }
        catch (EncoderFallbackException ex) { throw new FormatException("Az SQL-szöveg érvénytelen Unicode-karaktert tartalmaz.", ex); }

        var result = ParseNative(sql, 0);
        try
        {
            if (result.Error != IntPtr.Zero)
            {
                // PgQueryError's first field is char* message, also encoded as UTF-8.
                string? message = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(result.Error));
                throw new FormatException(message ?? "A PostgreSQL parser nem tudta feldolgozni az SQL-szöveget.");
            }
            int length = checked((int)result.Tree.Length);
            var bytes = new byte[length];
            Marshal.Copy(result.Tree.Data, bytes, 0, length);
            try { return ParseResult.Parser.ParseFrom(bytes); }
            catch (InvalidProtocolBufferException ex)
            {
                // E'\xFF' can produce a non-UTF-8 SQL literal even from valid Unicode source text.
                throw new FormatException("A parser érvénytelen UTF-8 adatot adott vissza. Ellenőrizd a szövegliterálok bájteszképjeit és az SQL forrását.", ex);
            }
        }
        finally { FreeNative(result); }
    }

    // ABI from libpg_query bundled with pgsqlparser 1.0.0: size_t + char*, then two char* fields.
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeProtobuf { public nuint Length; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeParseResult { public NativeProtobuf Tree; public IntPtr Stderr; public IntPtr Error; }

    [DllImport("libpg_query", EntryPoint = "pg_query_parse_protobuf_opts", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern NativeParseResult ParseNative([MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int options);
    [DllImport("libpg_query", EntryPoint = "pg_query_free_protobuf_parse_result", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void FreeNative(NativeParseResult result);
}
