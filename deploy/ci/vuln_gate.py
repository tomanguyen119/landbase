#!/usr/bin/env python3
"""Dependency vulnerability gate for CI (ADR-101).

Reads the JSON of `dotnet list package --vulnerable --include-transitive --format json` or `npm audit --json`, prints every finding of
severity high or above, writes a GitHub step summary when available, and fails (exit 1) only when a CRITICAL finding exists.
High findings are reported but do not block the build: they are triaged in the security review (docs/operations/SECURITY_BASELINE.md).

usage: vuln_gate.py dotnet <file.json> | vuln_gate.py npm <file.json>
"""
import json
import os
import sys

RANK = {"low": 1, "moderate": 2, "medium": 2, "high": 3, "critical": 4}


def dotnet_findings(doc):
    for project in doc.get("projects", []):
        name = os.path.basename(project.get("path", "?"))
        for fw in project.get("frameworks", []) or []:
            for kind in ("topLevelPackages", "transitivePackages"):
                for pkg in fw.get(kind, []) or []:
                    for v in pkg.get("vulnerabilities", []) or []:
                        yield (v.get("severity", "").lower(), f"{pkg.get('id')} {pkg.get('resolvedVersion')}", v.get("advisoryurl", ""), name)


def npm_findings(doc):
    for name, v in (doc.get("vulnerabilities") or {}).items():
        via = [x.get("url", "") for x in v.get("via", []) if isinstance(x, dict)]
        yield (v.get("severity", "").lower(), f"{name} {v.get('range', '')}", via[0] if via else "", "web")


def main():
    if len(sys.argv) != 3 or sys.argv[1] not in ("dotnet", "npm"):
        print(__doc__)
        return 2
    with open(sys.argv[2], encoding="utf-8") as f:
        text = f.read().strip()
    doc = json.loads(text) if text else {}
    findings = sorted(set((dotnet_findings if sys.argv[1] == "dotnet" else npm_findings)(doc)), key=lambda x: -RANK.get(x[0], 0))
    shown = [x for x in findings if RANK.get(x[0], 0) >= RANK["high"]]
    critical = [x for x in findings if x[0] == "critical"]
    lines = [f"### Dependency scan ({sys.argv[1]}): {len(findings)} finding(s), {len(shown)} high or critical, {len(critical)} critical"]
    lines += [f"- **{sev.upper()}** {pkg} ({where}) {url}" for sev, pkg, url, where in shown]
    print("\n".join(lines))
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n\n")
    if critical:
        print("::error::Critical vulnerabilities found – update or replace the package before merging.")
        return 1
    if shown:
        print("::warning::High vulnerabilities found – triage them (not blocking).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
