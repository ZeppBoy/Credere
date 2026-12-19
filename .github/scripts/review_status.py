#!/usr/bin/env python3
"""Keeps the `cross-review` commit status and the owner's labels in step with the PR's comments.

Run by the Review status workflow on pull request, review and comment events. It does two things:

1. The owner acts (a comment from the repository owner's account that no agent signed):
   - a line starting with "Decision", "Decisions" or "Owner decision(s)" on an issue sets its `Gate:` field to
     "—", removes `awaiting-owner`, and runs the Unblock tasks script, so the task can become
     `ready`. Write "Partial decision" to answer without clearing the gate.
   - a "Decision" or "Vectors approved" line on a pull request removes `awaiting-owner`.
   - an approving review removes `awaiting-owner`; a review requesting changes replaces it
     with the author's label (`awaiting-claude` or `awaiting-codex`).

2. It sets the `cross-review` commit status on the PR's head commit, which `main` requires:
   - success: the owner's own PR (no agent signature), an owner approval of the head commit,
     or a `Verdict: approve` from the other vendor after the head commit, with no
     `awaiting-owner` label holding it;
   - failure: the other vendor's latest verdict after the head commit is `changes requested`;
   - pending: a draft, no verdict yet, or a question to the owner still open.

Agents share one GitHub account, so the vendor comes from the signature line (AGENTS.md §16).
Needs the gh CLI with GH_TOKEN and GH_REPO; reads GITHUB_EVENT_NAME and GITHUB_EVENT_PATH.
"""
import json
import os
import re
import subprocess
import sys
from typing import List, Optional

AGENTS = ("Claude Code", "Codex", "Coordinator")
LABEL = {"Claude Code": "awaiting-claude", "Codex": "awaiting-codex"}
SIGNATURE = re.compile(r"^\s*[—–-]{1,2}\s*(Claude Code|Codex|Coordinator|Owner)\s*$")
VERDICT = re.compile(r"^\W*verdict\W*(approve|changes requested)\b", re.I | re.M)
DECISION = re.compile(r"^\W*(owner\s+)?decisions?\b", re.I | re.M)
VECTORS_APPROVED = re.compile(r"^\W*vectors approved\b", re.I | re.M)
GATE = re.compile(r"(Gate:[ \t]*)[^·\n]*?(?=[ \t]*·|[ \t]*$)", re.M)
CONTEXT = "cross-review"


def gh(*args: str) -> str:
    return subprocess.run(["gh", *args], check=True, capture_output=True, text=True).stdout


def api(path: str):
    return json.loads(gh("api", path))


def api_all(path: str) -> List[dict]:
    pages = json.loads(gh("api", "--paginate", "--slurp", path))
    return [item for page in pages for item in page]


def signature(body: Optional[str]) -> Optional[str]:
    lines = [line for line in (body or "").splitlines() if line.strip()]
    match = SIGNATURE.match(lines[-1]) if lines else None
    return match.group(1) if match else None


def is_owner(login: str, body: Optional[str], owner: str) -> bool:
    return login == owner and signature(body) not in AGENTS


def labels_of(item: dict) -> List[str]:
    return [label["name"] for label in item.get("labels", [])]


def edit_labels(repo: str, number: int, remove: List[str], add: List[str]) -> None:
    current = set(labels_of(api(f"repos/{repo}/issues/{number}")))
    args = []
    for name in remove:
        if name in current:
            args += ["--remove-label", name]
    for name in add:
        if name not in current:
            args += ["--add-label", name]
    if args:
        gh("issue", "edit", str(number), *args)


def clear_gate(repo: str, number: int) -> None:
    body = api(f"repos/{repo}/issues/{number}")["body"] or ""
    cleared = GATE.sub(lambda m: m.group(1) + "—", body, count=1)
    if cleared != body:
        gh("api", "-X", "PATCH", f"repos/{repo}/issues/{number}", "-f", f"body={cleared}")
        print(f"#{number}: gate cleared")
    edit_labels(repo, number, ["awaiting-owner"], [])
    script = os.path.join(os.path.dirname(os.path.abspath(__file__)), "unblock_tasks.py")
    print(subprocess.run([sys.executable, script], check=True, capture_output=True, text=True).stdout)


def set_status(repo: str, sha: str, state: str, description: str) -> None:
    gh("api", "-X", "POST", f"repos/{repo}/statuses/{sha}", "-f", f"state={state}",
       "-f", f"context={CONTEXT}", "-f", f"description={description[:140]}")
    print(f"{CONTEXT}: {state} ({description})")


def evaluate(repo: str, number: int, owner: str) -> None:
    pr = api(f"repos/{repo}/pulls/{number}")
    if pr["state"] != "open":
        return
    sha = pr["head"]["sha"]
    author = signature(pr["body"])
    if author not in AGENTS:
        set_status(repo, sha, "success", "Owner's pull request: no cross-vendor review needed")
        return
    if pr["draft"]:
        set_status(repo, sha, "pending", "Draft")
        return
    reviews = api_all(f"repos/{repo}/pulls/{number}/reviews?per_page=100")
    if any(r["user"]["login"] == owner and r["state"] == "APPROVED" and r["commit_id"] == sha
           and signature(r["body"]) not in AGENTS for r in reviews):
        set_status(repo, sha, "success", "Approved by the owner")
        return

    since = api(f"repos/{repo}/commits/{sha}")["commit"]["committer"]["date"]
    reviewers = [a for a in ("Claude Code", "Codex") if a != author]
    entries = [(c["created_at"], c["body"]) for c in api_all(f"repos/{repo}/issues/{number}/comments?per_page=100")]
    entries += [(r["submitted_at"], r["body"]) for r in reviews if r.get("submitted_at")]
    verdict = None
    for when, body in sorted(e for e in entries if e[0] and e[0] >= since):
        match = VERDICT.search(body or "")
        if match and signature(body) in reviewers:
            verdict = (match.group(1).lower(), signature(body))
    who = " or ".join(reviewers)
    if verdict is None:
        set_status(repo, sha, "pending", f"Waiting for a verdict from {who} on the head commit")
    elif verdict[0] != "approve":
        set_status(repo, sha, "failure", f"Changes requested by {verdict[1]}")
    elif "awaiting-owner" in labels_of(pr):
        set_status(repo, sha, "pending", f"Approved by {verdict[1]}; waiting for the owner")
    else:
        set_status(repo, sha, "success", f"Approved by {verdict[1]}")


def main() -> int:
    repo = os.environ["GH_REPO"]
    owner = repo.split("/")[0]
    event_name = os.environ["GITHUB_EVENT_NAME"]
    with open(os.environ["GITHUB_EVENT_PATH"], encoding="utf-8") as f:
        event = json.load(f)

    if event_name == "issue_comment":
        issue, comment = event["issue"], event["comment"]
        number = issue["number"]
        if is_owner(comment["user"]["login"], comment["body"], owner):
            body = comment["body"] or ""
            if "pull_request" not in issue:
                if DECISION.search(body):
                    clear_gate(repo, number)
                return 0
            if DECISION.search(body) or VECTORS_APPROVED.search(body):
                edit_labels(repo, number, ["awaiting-owner"], [])
        if "pull_request" in issue:
            evaluate(repo, number, owner)
        return 0

    if event_name == "pull_request_review":
        review, pr = event["review"], event["pull_request"]
        if event["action"] == "submitted" and is_owner(review["user"]["login"], review["body"], owner):
            state = review["state"].lower()
            if state == "approved":
                edit_labels(repo, pr["number"], ["awaiting-owner"], [])
            elif state == "changes_requested":
                author = signature(pr["body"])
                edit_labels(repo, pr["number"], ["awaiting-owner"], [LABEL[author]] if author in LABEL else [])
        evaluate(repo, pr["number"], owner)
        return 0

    if event_name == "pull_request":
        evaluate(repo, event["pull_request"]["number"], owner)
        return 0

    if event_name == "workflow_dispatch":
        for number in gh("pr", "list", "--state", "open", "--json", "number", "--jq", ".[].number").split():
            evaluate(repo, int(number), owner)
    return 0


if __name__ == "__main__":
    sys.exit(main())
