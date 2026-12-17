using System.Runtime.InteropServices;
using System.Text;
using PgSqlParser.Utils;

namespace TreeSitterProbe;

// Kísérleti C API-kötés. A visszaadott fa már csak menedzselt adat; natív pointert nem adunk ki.
internal static class NativeTree
{
    private const string Library = "tree_sitter_probe";
    [StructLayout(LayoutKind.Sequential)]
    private struct Node
    {
        public uint C0, C1, C2, C3;
        public IntPtr Id, Tree;
    }
    internal sealed record SyntaxNode(string Kind, int Start, int End, bool Error, IReadOnlyList<SyntaxNode> Children);
    internal static void Load(string path) => NativeLibrary.SetDllImportResolver(typeof(NativeTree).Assembly,
        (name, _, _) => name == Library ? NativeLibrary.Load(Path.GetFullPath(path)) : IntPtr.Zero);

    internal static SyntaxNode Parse(string source)
    {
        byte[] bytes = new UTF8Encoding(false, true).GetBytes(source);
        var offsets = new Utf8OffsetMapper(source);
        IntPtr parser = ts_parser_new(), tree = IntPtr.Zero;
        if (parser == IntPtr.Zero) throw new InvalidOperationException("Tree-sitter allocation failed.");
        try
        {
            if (!ts_parser_set_language(parser, tree_sitter_plpgsql())) throw new InvalidOperationException("Tree-sitter grammar ABI mismatch.");
            tree = ts_parser_parse_string(parser, IntPtr.Zero, bytes, checked((uint)bytes.Length));
            if (tree == IntPtr.Zero) throw new InvalidOperationException("Tree-sitter did not return a tree.");
            return Copy(ts_tree_root_node(tree));
        }
        finally
        {
            if (tree != IntPtr.Zero) ts_tree_delete(tree);
            ts_parser_delete(parser);
        }
        SyntaxNode Copy(Node node)
        {
            var children = new List<SyntaxNode>();
            for (uint i = 0; i < ts_node_named_child_count(node); i++) children.Add(Copy(ts_node_named_child(node, i)));
            return new(Marshal.PtrToStringUTF8(ts_node_type(node))!, offsets.ToCharOffset(checked((int)ts_node_start_byte(node))),
                offsets.ToCharOffset(checked((int)ts_node_end_byte(node))), ts_node_has_error(node), children);
        }
    }
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tree_sitter_plpgsql();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr ts_parser_new();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void ts_parser_delete(IntPtr parser);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool ts_parser_set_language(IntPtr parser, IntPtr language);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr ts_parser_parse_string(IntPtr parser, IntPtr oldTree, byte[] source, uint length);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void ts_tree_delete(IntPtr tree);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern Node ts_tree_root_node(IntPtr tree);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr ts_node_type(Node node);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern uint ts_node_start_byte(Node node);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern uint ts_node_end_byte(Node node);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern uint ts_node_named_child_count(Node node);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern Node ts_node_named_child(Node node, uint index);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool ts_node_has_error(Node node);
}
