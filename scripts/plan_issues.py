#!/usr/bin/env python3
"""Creates one GitHub issue per task in a milestone plan (docs/plans/m<n>.md).

Each issue body is the task brief from docs/parallel-development.md: the plan line that the
Unblock tasks workflow reads (Depends on, Gate), the goal, the owned paths and the matching
`.task-paths` block, and a "Read first" list: the minimum context for the task, built from
the docs the task owns or names, the ADRs it cites, and the area rules in .claude/rules/
whose `paths:` match its owned paths (AGENTS.md §15).

It also creates the status and lane labels. Existing issues (same title) are skipped, so
it is safe to re-run.

Usage:  python3 scripts/plan_issues.py docs/plans/m3.md [--dry-run]
Needs an authenticated gh, run from the repository root.
"""
import argparse
import fnmatch
import glob
import os
import re
import subprocess
import sys
from typing import Dict, List, Optional

TASK_ID = re.compile(r"^M\d+-[0-9A-Z]+$")
LABELS = [
    ("awaiting-owner", "B60205", "The owner acts next: approve vectors, answer, or merge"),
    ("awaiting-claude", "5319E7", "Claude Code acts next: review, recompute, or address findings"),
    ("awaiting-codex", "0E8A16", "Codex acts next: review, recompute, or address findings"),
    ("lane:claude", "D4C5F9", "Task in Claude Code's lane"),
    ("lane:codex", "C2E0C6", "Task in Codex's lane"),
    ("blocked", "B60205", "A dependency is not merged or an owner decision is open"),
    ("vectors-first", "D93F0B", "Reference vectors approved before implementation"),
]


def gh(*args: str) -> str:
    return subprocess.run(["gh", *args], check=True, capture_output=True, text=True).stdout


def parse_prefixes(text: str) -> Dict[str, str]:
    """Reads lines such as "`D/` and `DT/` are `src/...` and `tests/...`"."""
    pairs: Dict[str, str] = {}
    for line in text.splitlines():
        for sentence in re.split(r"\.\s", line):
            if " are " not in sentence and "expand to" not in sentence:
                continue
            tokens = re.findall(r"`([^`]+)`", sentence)
            short = [t for t in tokens if re.fullmatch(r"[A-Z]{1,3}/", t)]
            full = [t for t in tokens if "Credere" in t and t not in short]
            if short and len(short) == len(full):
                pairs.update(zip(short, full))
    return pairs


def expand(path: str, prefixes: Dict[str, str]) -> str:
    for short in sorted(prefixes, key=len, reverse=True):
        if path.startswith(short):
            return prefixes[short] + path[len(short):]
    return path


def parse_tasks(text: str) -> List[Dict[str, str]]:
    tasks: List[Dict[str, str]] = []
    header: Optional[List[str]] = None
    for line in text.splitlines():
        if not line.startswith("|"):
            header = None if not line.strip() else header
            continue
        cells = [c.strip() for c in line.strip().strip("|").split(" | ")]
        if cells and cells[0] == "ID":
            header = cells
            continue
        if header and cells and TASK_ID.match(cells[0]):
            if len(cells) != len(header):
                sys.exit(f"{cells[0]}: {len(cells)} cells, header has {len(header)}")
            tasks.append(dict(zip(header, cells)))
    return tasks


def area_rules() -> Dict[str, List[str]]:
    rules: Dict[str, List[str]] = {}
    for path in sorted(glob.glob(".claude/rules/*.md")):
        with open(path, encoding="utf-8") as f:
            text = f.read()
        match = re.match(r"---\n(.*?)\n---", text, re.S)
        if match:
            rules[path] = re.findall(r'-\s*"([^"]+)"', match.group(1))
    return rules


def contract_ancestors(task: Dict[str, str], by_id: Dict[str, Dict[str, str]]) -> List[Dict[str, str]]:
    """Contract tasks (ids like M3-C2) in the same lane that the task depends on, directly or not."""
    found: List[Dict[str, str]] = []
    stack = re.findall(r"M\d+-[0-9A-Z]+", task["Depends on"])
    seen = set()
    while stack:
        dep = stack.pop()
        if dep in seen or dep not in by_id:
            continue
        seen.add(dep)
        parent = by_id[dep]
        stack.extend(re.findall(r"M\d+-[0-9A-Z]+", parent["Depends on"]))
        if "-C" in dep and parent.get("Lane", "—") == task.get("Lane", "—"):
            found.append(parent)
    return sorted(found, key=lambda t: t["ID"])


def owned_docs(task: Dict[str, str]) -> List[str]:
    """Docs a task owns, as `path` plus any section note. The ADR index is skipped; an ADR glob
    such as docs/adr/*-m3-api-auth.md stands for the ADR the task adds."""
    entries: List[str] = []
    for doc, note in re.findall(r"`(docs/[^`]+?\.md)`(\s*\([^)]*\))?", task["Owned paths"]):
        if doc == "docs/adr/README.md":
            continue
        if "*" in doc and not doc.startswith("docs/adr/"):
            continue
        entries.append(f"`{doc}`{note}")
    return entries


def read_first(task: Dict[str, str], plan: str, owned: List[str], rules: Dict[str, List[str]],
               by_id: Dict[str, Dict[str, str]]) -> List[str]:
    items: List[str] = [f"`{plan}`, the row for {task['ID']}"]
    gate = task.get("Gate", "—")
    if gate not in ("—", "-", ""):
        items.append(f"`{plan}`, \"Owner decisions\" {gate}, and the decisions recorded on this issue")
    seen = set()
    for entry in owned_docs(task):
        doc = entry.split("`")[1]
        if doc not in seen:
            seen.add(doc)
            items.append(entry)
    for parent in contract_ancestors(task, by_id):
        for entry in owned_docs(parent):
            doc = entry.split("`")[1]
            if doc not in seen and not doc.startswith("docs/plans/"):
                seen.add(doc)
                items.append(f"{entry}, as settled by {parent['ID']}")
    text = task["Goal"]
    for doc in re.findall(r"(docs/[\w./-]+?\.md)", text):
        if doc not in seen:
            seen.add(doc)
            items.append(f"`{doc}`")
    for number in sorted(set(re.findall(r"ADR-(\d{4})", text + task["Owned paths"]))):
        for adr in glob.glob(f"docs/adr/{number}-*.md"):
            if adr not in seen:
                seen.add(adr)
                items.append(f"`{adr}`")
    sources = [p for p in owned if not p.startswith("docs/")]
    for rule, patterns in rules.items():
        if any(fnmatch.fnmatch(p, pat) for p in sources for pat in patterns):
            items.append(f"`{rule}` (area rules, AGENTS.md §15)")
    return items


def brief(task: Dict[str, str], plan: str, prefixes: Dict[str, str], rules: Dict[str, List[str]],
          by_id: Dict[str, Dict[str, str]]) -> str:
    owned = [expand(p, prefixes) for p in re.findall(r"`([^`]+)`", task["Owned paths"])]
    title = issue_title(task)
    gate = task.get("Gate", "—")
    vectors = task.get("Vectors first", "—")
    gate_note = "" if gate in ("—", "-", "") else (
        f"\n\n**Gate {gate}:** the owner records the decisions on this issue, then edits `Gate:` above "
        "to `—`; the Unblock tasks workflow then moves the issue to `ready` once its dependencies are done.")
    vector_text = vectors if vectors not in ("—", "") else "None."
    if vectors.startswith("Yes"):
        vector_text += (". Commit the vectors with their sources first, open a draft PR, and wait for the "
                        "cross-vendor recomputation and the owner's \"Vectors approved\" before implementing.")
    reading = "\n".join(f"- {item}" for item in read_first(task, plan, owned, rules, by_id))
    paths = "\n".join([f"# {task['ID']}"] + owned)
    return f"""## {title}

Milestone plan: {plan} · Depends on: {task['Depends on']} · Gate: {gate} · Size: {task.get('Size', '—')}

### Goal
{task['Goal']}{gate_note}

### Read first
{reading}

This is the minimum context for the task (AGENTS.md is always loaded). Read further only when the task needs it. When documents disagree, apply AGENTS.md §17.

### Owned paths (from the plan)
{task['Owned paths']}

A doc entry with a section in parentheses means only that section of the doc.

### `.task-paths` for the worktree
```text
{paths}
```

### Reference vectors
{vector_text}

### Acceptance
- Matches the plan entry and the docs it names.
- AGENTS.md §14 checks pass on a branch rebased on `main`.
- Reviewed by an agent from the other vendor (AGENTS.md §16); public contracts approved by the owner (AGENTS.md §13).
- Exactly one status label on the PR while it is open (docs/parallel-development.md, "Status labels").

### Out of bounds
Anything outside the owned paths, and the serialized files unless listed above. Report status changes in the PR, not in `docs/status.md`.
"""


def issue_title(task: Dict[str, str]) -> str:
    match = re.match(r"\*\*(.+?)\*\*", task["Goal"])
    name = match.group(1).rstrip(".") if match else task["Goal"][:60]
    return f"{task['ID']}: {name}"


def labels_for(task: Dict[str, str]) -> str:
    milestone = "m" + re.match(r"M(\d+)", task["ID"]).group(1)
    labels = [milestone, "blocked"]
    lane = task.get("Lane", "—")
    if lane in ("claude", "codex"):
        labels.append(f"lane:{lane}")
    if task.get("Vectors first", "—").startswith("Yes"):
        labels.append("vectors-first")
    return ",".join(labels)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("plan", help="path of the plan, for example docs/plans/m3.md")
    parser.add_argument("--dry-run", action="store_true", help="print the issues without creating them")
    parser.add_argument("--show", metavar="ID", help="print the full brief for one task and exit")
    args = parser.parse_args()

    with open(args.plan, encoding="utf-8") as f:
        text = f.read()
    tasks = parse_tasks(text)
    if not tasks:
        sys.exit(f"no task tables found in {args.plan}")
    prefixes = parse_prefixes(text)
    rules = area_rules()
    by_id = {t["ID"]: t for t in tasks}

    if args.show:
        task = next((t for t in tasks if t["ID"] == args.show), None)
        if task is None:
            sys.exit(f"{args.show} is not in {args.plan}")
        print(brief(task, args.plan, prefixes, rules, by_id))
        return 0

    if not args.dry_run:
        for name, color, description in LABELS:
            gh("label", "create", name, "--color", color, "--description", description, "--force")
        existing = set(gh("issue", "list", "--state", "all", "--limit", "1000",
                          "--json", "title", "--jq", ".[].title").splitlines())
    else:
        existing = set()

    for task in tasks:
        title, labels = issue_title(task), labels_for(task)
        if title in existing:
            print(f"skip: {title} (exists)")
            continue
        if args.dry_run:
            print(f"DRY: {title} [{labels}]")
            continue
        gh("issue", "create", "--title", title, "--label", labels, "--body", brief(task, args.plan, prefixes, rules, by_id))
        print(f"created: {title}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
