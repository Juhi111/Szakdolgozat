"""Summarize Coverlet JSON and compare covered source points (not just percentages)."""
import argparse
import hashlib
import json
from pathlib import Path


def source_path(path):
    path = path.replace("\\", "/")
    marker = "/SqlPlanVisualizer/"
    return path.rsplit(marker, 1)[-1]


def points(directory):
    reports = list(Path(directory).rglob("coverage.json"))
    if not reports:
        raise SystemExit(f"No Coverlet JSON report in {directory}")
    result = {}
    for report in reports:
        for module, documents in json.loads(report.read_text(encoding="utf-8-sig")).items():
            lines, branches = result.setdefault(Path(module).name, ({}, {}))
            for document, classes in documents.items():
                source = source_path(document)
                for class_name, methods in classes.items():
                    for method_name, coverage in methods.items():
                        for line, hits in coverage["Lines"].items():
                            key = (source, int(line))
                            lines[key] = lines.get(key, False) or hits > 0
                        for branch in coverage["Branches"]:
                            key = (source, class_name, method_name, branch["Line"], branch["Offset"],
                                   branch["EndOffset"], branch["Path"], branch["Ordinal"])
                            branches[key] = branches.get(key, False) or branch["Hits"] > 0
    return result


def summarize(coverage):
    for module, (lines, branches) in sorted(coverage.items()):
        for kind, values in (("line", lines), ("branch", branches)):
            covered = sorted(key for key, hit in values.items() if hit)
            digest = hashlib.sha256(json.dumps(covered, ensure_ascii=True).encode()).hexdigest()
            print(f"COVERAGE {module} {kind}: {len(covered)}/{len(values)} "
                  f"({100 * len(covered) / max(1, len(values)):.2f}%) SHA256={digest}")


def compare(baseline, candidate):
    lost_count = 0
    for module, (old_lines, old_branches) in sorted(baseline.items()):
        new_lines, new_branches = candidate.get(module, ({}, {}))
        for kind, old, new in (("line", old_lines, new_lines), ("branch", old_branches, new_branches)):
            lost = sorted(key for key, hit in old.items() if hit and not new.get(key))
            gained = sum(hit and not old.get(key) for key, hit in new.items())
            print(f"COMPARE {module} {kind}: lost={len(lost)} gained={gained}")
            for key in lost:
                print(f"LOST {module} {kind}: {key}")
            lost_count += len(lost)
    return lost_count


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("candidate")
    parser.add_argument("--baseline")
    args = parser.parse_args()
    candidate = points(args.candidate)
    summarize(candidate)
    if args.baseline:
        return bool(compare(points(args.baseline), candidate))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
