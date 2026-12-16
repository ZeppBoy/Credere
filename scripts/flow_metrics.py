#!/usr/bin/env python3
"""Where did the pull requests' time go? Sums, for every PR open during the period, the time
it spent under each status label (docs/parallel-development.md, "Status labels"), plus the
time it was open with no status label, and the open-to-merge time of the PRs merged.

Usage:  python3 scripts/flow_metrics.py [--days 7] [--repo OWNER/NAME]
Needs an authenticated gh. Reads only; changes nothing.
"""
import argparse
import json
import statistics
import subprocess
import sys
from datetime import datetime, timedelta, timezone
from typing import Dict, List, Optional, Tuple

STATUS = ("awaiting-owner", "awaiting-claude", "awaiting-codex")
NONE = "(no status label)"


def gh_json(path: str):
    out = subprocess.run(["gh", "api", path], check=True, capture_output=True, text=True).stdout
    return json.loads(out)


def pages(path: str) -> List[dict]:
    items: List[dict] = []
    page = 1
    sep = "&" if "?" in path else "?"
    while True:
        batch = gh_json(f"{path}{sep}per_page=100&page={page}")
        if not batch:
            return items
        items.extend(batch)
        if len(batch) < 100:
            return items
        page += 1


def ts(value: Optional[str]) -> Optional[datetime]:
    return datetime.fromisoformat(value.replace("Z", "+00:00")) if value else None


def label_intervals(pr: dict, events: List[dict], start: datetime, end: datetime) -> Dict[str, float]:
    """Hours per status label (or none) between start and end, from the PR's label events."""
    opened, closed = ts(pr["created_at"]), ts(pr.get("closed_at")) or end
    lo, hi = max(opened, start), min(closed, end)
    hours: Dict[str, float] = {}
    if hi <= lo:
        return hours
    changes: List[Tuple[datetime, str, str]] = []
    for e in events:
        if e.get("event") in ("labeled", "unlabeled") and e.get("label", {}).get("name") in STATUS:
            changes.append((ts(e["created_at"]), e["event"], e["label"]["name"]))
    changes.sort()
    active: set = set()
    cursor = opened
    for when, kind, name in changes + [(closed, "end", "")]:
        a, b = max(cursor, lo), min(when, hi)
        if b > a:
            bucket = sorted(active)[0] if active else NONE
            hours[bucket] = hours.get(bucket, 0.0) + (b - a).total_seconds() / 3600
        cursor = max(cursor, when)
        if kind == "labeled":
            active.add(name)
        elif kind == "unlabeled":
            active.discard(name)
    return hours


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--days", type=int, default=7)
    parser.add_argument("--repo", default=None, help="OWNER/NAME; defaults to the current repository")
    args = parser.parse_args()
    repo = args.repo or subprocess.run(["gh", "repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner"],
                                       check=True, capture_output=True, text=True).stdout.strip()
    end = datetime.now(timezone.utc)
    start = end - timedelta(days=args.days)

    prs = [p for p in pages(f"repos/{repo}/pulls?state=all&sort=updated&direction=desc")
           if ts(p["updated_at"]) >= start or p["state"] == "open"]
    totals: Dict[str, float] = {}
    per_pr: List[Tuple[int, str, Dict[str, float]]] = []
    cycle: List[float] = []
    for pr in prs:
        events = pages(f"repos/{repo}/issues/{pr['number']}/events")
        hours = label_intervals(pr, events, start, end)
        if not hours:
            continue
        per_pr.append((pr["number"], pr["title"], hours))
        for k, v in hours.items():
            totals[k] = totals.get(k, 0.0) + v
        merged = ts(pr.get("merged_at"))
        if merged and merged >= start:
            cycle.append((merged - ts(pr["created_at"])).total_seconds() / 3600)

    all_hours = sum(totals.values()) or 1.0
    print(f"# Flow metrics, {repo}, last {args.days} days ({start:%Y-%m-%d} to {end:%Y-%m-%d})\n")
    print("| Waiting on | Hours | Share |\n|---|---:|---:|")
    for k in list(STATUS) + [NONE]:
        if k in totals:
            print(f"| {k} | {totals[k]:.1f} | {100 * totals[k] / all_hours:.0f}% |")
    if cycle:
        print(f"\nPRs merged: {len(cycle)}; open-to-merge median {statistics.median(cycle):.1f} h, "
              f"longest {max(cycle):.1f} h.")
    print("\n## Longest waits\n\n| PR | Waiting on | Hours |\n|---|---|---:|")
    waits = sorted(((n, t, k, v) for n, t, h in per_pr for k, v in h.items()), key=lambda x: -x[3])[:10]
    for n, title, k, v in waits:
        print(f"| #{n} {title[:60]} | {k} | {v:.1f} |")
    if totals.get(NONE):
        print(f"\n{totals[NONE]:.1f} h of open PR time had no status label: either the PR predates the labels "
              "or an agent forgot to set one (AGENTS.md §16).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
