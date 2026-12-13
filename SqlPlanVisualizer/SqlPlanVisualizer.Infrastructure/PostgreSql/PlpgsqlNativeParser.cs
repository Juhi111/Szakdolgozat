using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Google.Protobuf;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>UTF-8 illesztés a pgsqlparser csomag PostgreSQL PL/pgSQL-elemzőjéhez és tokenizálójához.</summary>
internal static class PlpgsqlNativeParser
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    internal sealed record Token(int Start, int End, string Text, int Line);

    internal static JsonDocument Parse(string definition)
    {
        Validate(definition);
        var result = ParseNative(definition);
        try
        {
            CheckError(result.Error);
            return JsonDocument.Parse(Marshal.PtrToStringUTF8(result.Tree) ?? "[]");
        }
        finally { FreeParse(result); }
    }

    internal static IReadOnlyList<Token> Scan(string sql)
    {
        Validate(sql);
        var result = ScanNative(sql);
        try
        {
            CheckError(result.Error);
            var bytes = new byte[checked((int)result.Tree.Length)];
            Marshal.Copy(result.Tree.Data, bytes, 0, bytes.Length);
            var source = Utf8.GetBytes(sql);
            var scan = ScanResult.Parser.ParseFrom(bytes);
            var tokens = new List<Token>();
            int previousByteEnd = 0, previousCharacterEnd = 0, line = 1;
            foreach (var token in scan.Tokens)
            {
                // A rendezett tokenek között csak az új bájtokat és sorokat járjuk be.
                int start = previousCharacterEnd + Utf8.GetCharCount(source.AsSpan(previousByteEnd, token.Start - previousByteEnd));
                int end = start + Utf8.GetCharCount(source.AsSpan(token.Start, token.End - token.Start));
                line += sql.AsSpan(previousCharacterEnd, start - previousCharacterEnd).Count('\n');
                int tokenLine = line;
                string text = sql[start..end];
                line += text.AsSpan().Count('\n');
                previousByteEnd = token.End;
                previousCharacterEnd = end;
                if (text.StartsWith("--", StringComparison.Ordinal) || text.StartsWith("/*", StringComparison.Ordinal)) continue;
                tokens.Add(new(start, end, text, tokenLine));
            }
            return tokens;
        }
        catch (InvalidProtocolBufferException ex) { throw new FormatException("A PL/pgSQL tokenek feldolgozása nem sikerült.", ex); }
        finally { FreeScan(result); }
    }

    private static void Validate(string value)
    {
        if (value.Contains('\0')) throw new FormatException("A rutindefiníció NUL karaktert tartalmaz.");
        try { _ = Utf8.GetByteCount(value); }
        catch (EncoderFallbackException ex) { throw new FormatException("A rutindefiníció érvénytelen Unicode-karaktert tartalmaz.", ex); }
    }
    private static void CheckError(IntPtr error)
    {
        if (error != IntPtr.Zero) throw new FormatException(Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(error)) ?? "A PL/pgSQL feldolgozása nem sikerült.");
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativePlpgsqlResult { public IntPtr Tree; public IntPtr Error; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeProtobuf { public nuint Length; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeScanResult { public NativeProtobuf Tree; public IntPtr Stderr; public IntPtr Error; }
    [DllImport("libpg_query", EntryPoint = "pg_query_parse_plpgsql", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern NativePlpgsqlResult ParseNative([MarshalAs(UnmanagedType.LPUTF8Str)] string sql);
    [DllImport("libpg_query", EntryPoint = "pg_query_free_plpgsql_parse_result", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void FreeParse(NativePlpgsqlResult result);
    [DllImport("libpg_query", EntryPoint = "pg_query_scan", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern NativeScanResult ScanNative([MarshalAs(UnmanagedType.LPUTF8Str)] string sql);
    [DllImport("libpg_query", EntryPoint = "pg_query_free_scan_result", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void FreeScan(NativeScanResult result);
}
