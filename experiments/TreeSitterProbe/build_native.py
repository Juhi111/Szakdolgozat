"""Build pinned Tree-sitter + PL/pgSQL grammar. No generated sources/binaries enter git."""
import argparse
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parent
PINS = {
    'runtime': ('https://github.com/tree-sitter/tree-sitter.git', 'da6fe9beb4f7f67beb75914ca8e0d48ae48d6406'),
    'postgres': ('https://github.com/gmr/tree-sitter-postgres.git', 'efc03235e040e23a9d919ebec9dc38dabe003f3f'),
}
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--sources', type=Path, default=ROOT / '.native' / 'sources')
args = parser.parse_args()
output = ROOT / '.native'
output.mkdir(exist_ok=True)
sources = args.sources.resolve()
for name, (url, commit) in PINS.items():
    checkout = sources / name
    if not checkout.exists():
        checkout.mkdir(parents=True)
        subprocess.run(['git', 'init', str(checkout)], check=True)
        subprocess.run(['git', '-C', str(checkout), 'remote', 'add', 'origin', url], check=True)
        subprocess.run(['git', '-C', str(checkout), 'fetch', '--depth=1', 'origin', commit], check=True)
        subprocess.run(['git', '-C', str(checkout), '-c', 'advice.detachedHead=false', 'checkout', commit], check=True,
                       env={**os.environ, 'GIT_LFS_SKIP_SMUDGE': '1'})
    actual = subprocess.check_output(['git', '-C', str(checkout), 'rev-parse', 'HEAD'], text=True).strip()
    dirty = subprocess.check_output(['git', '-C', str(checkout), 'status', '--porcelain'], text=True).strip()
    if actual != commit or dirty:
        raise SystemExit(f'{checkout}: expected clean pinned commit {commit}, got {actual}')
includes = [sources / 'runtime/lib/include', sources / 'runtime/lib/src', sources / 'postgres/plpgsql/src']
units = [sources / 'runtime/lib/src/lib.c', sources / 'postgres/plpgsql/src/parser.c', sources / 'postgres/plpgsql/src/scanner.c']
if os.name == 'nt':
    # Run inside an x64 Visual Studio Native Tools prompt (MSVC C11 support required).
    exports = ['tree_sitter_plpgsql', 'ts_parser_new', 'ts_parser_delete', 'ts_parser_set_language',
               'ts_parser_parse_string', 'ts_tree_delete', 'ts_tree_root_node', 'ts_node_type',
               'ts_node_start_byte', 'ts_node_end_byte', 'ts_node_named_child_count', 'ts_node_named_child', 'ts_node_has_error']
    definition = output / 'exports.def'
    definition.write_text('EXPORTS\n' + '\n'.join(exports) + '\n')
    library = output / 'tree_sitter_probe.dll'
    command = ['cl', '/nologo', '/LD', '/O2', '/std:c11', '/D_CRT_SECURE_NO_WARNINGS']
    command += ['/I' + str(p) for p in includes] + [str(p) for p in units]
    command += ['/link', '/DEF:' + str(definition), '/OUT:' + str(library)]
else:
    library = output / ('libtree_sitter_probe.dylib' if sys.platform == 'darwin' else 'libtree_sitter_probe.so')
    command = [os.environ.get('CC', 'cc'), '-O2', '-std=c11', '-D_DEFAULT_SOURCE', '-fPIC',
               '-dynamiclib' if sys.platform == 'darwin' else '-shared']
    command += ['-I' + str(p) for p in includes] + [str(p) for p in units] + ['-o', str(library)]
subprocess.run(command, cwd=output, check=True)
print(library)
