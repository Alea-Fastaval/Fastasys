"""Append a Cobertura coverage report to the GitHub Actions job summary."""

import argparse
import os
from pathlib import Path
import xml.etree.ElementTree as ET


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("component", choices=("Backend", "Frontend"))
    parser.add_argument("report", type=Path)
    args = parser.parse_args()

    coverage = ET.parse(args.report).getroot()
    lines = []
    for label, key in (("Lines", "lines"), ("Branches", "branches")):
        covered = int(coverage.attrib[f"{key}-covered"])
        total = int(coverage.attrib[f"{key}-valid"])
        if not 0 <= covered <= total or (key == "lines" and total == 0):
            raise ValueError(f"{args.report}: invalid {key} coverage ({covered}/{total})")
        rate = f"{covered / total:.1%}" if total else "N/A"
        lines.append(f"| {label} | {covered:,} / {total:,} | {rate} |")

    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
        summary.write(
            f"## {args.component} code coverage\n\n"
            "| Metric | Covered / total | Coverage |\n"
            "| --- | ---: | ---: |\n"
            + "\n".join(lines)
            + f"\n\nDownload `{args.component.lower()}-coverage` under **Artifacts**"
            " for the per-file and line data.\n"
        )


if __name__ == "__main__":
    main()
