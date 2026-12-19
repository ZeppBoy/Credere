# Parallel development with several agents

**Status:** Approved (2026-11-19).

This document describes how two or more AI coding agents (Claude Code and Codex, usually run side by side from Rider's Air agent workspace, or any tool that follows [`AGENTS.md`](../AGENTS.md)) and human contributors work on Credere at the same time without blocking each other or breaking `main`. The per-milestone task breakdowns live in [`plans/`](plans/README.md). The rules in AGENTS.md still apply in full, CLAUDE.md adds Claude Code specifics, and this document adds the rules that only matter when several agents run at once. AGENTS.md §16 summarises them for every tool.

## Principles

1. **One task, one agent, one worktree, one branch.** No two agents share a working directory or a branch.
2. **Contracts before fan-out.** Each milestone starts with a short serial set of tasks that land the types and interfaces the rest of the work compiles against. Those tasks land real, tested code, not stubs. Parallel tasks start only once those contracts are on `main`.
3. **A file has one writer at a time.** Each task owns a list of paths. Shared hotspots (the [serialized files](#serialized-files)) change only in tasks created for that purpose.
4. **Shared state lives on GitHub, not on a disk.** Claims, progress and handoffs go in the task's issue and pull request. `docs/working-notes/` is gitignored and exists only in one worktree, so other agents never see it.
5. **The owner remains the gate.** Agents produce reviewable work faster than one person can review it. The plan therefore limits concurrency and batches approvals; it does not relax them.
6. **A different vendor checks the work.** Reference vectors and PRs written by a Claude agent are recomputed or reviewed by a Codex agent, and the other way round. Two models from different vendors are less likely to make the same mistake than one model checking itself.
7. **The fences are enforced, not only described.** The pre-commit hook rejects files outside the task's owned paths, and `.claude/settings.json`, `.codex/` and the hooks protect the serialized files. A rule that only lives in prose holds for one tool at best.

## Roles

| Role | Who | Does | Does not |
|---|---|---|---|
| **Owner** | Human | Decides open questions. Approves plans, reference vectors without a published source, and PRs that change CODEOWNERS paths. | Merge by hand: GitHub merges once the checks pass. |
| **Coordinator** | The owner, or one agent session in the main checkout | Watches the flow and fixes labels. The `Plan issues` workflow creates the task issues, and the `Review status` and `Unblock tasks` workflows move them to `ready` after the owner's decisions and the merges; the coordinator handles what they skip. Tells open PRs to rebase. Updates `docs/status.md`. Runs each milestone's close-out task. | Implement a task while also coordinating. |
| **Implementer** | 2–3 agent sessions, each in its own worktree | Claims one `ready` task, implements it inside the task's owned paths, opens a PR and turns on auto-merge. Opens follow-up issues. | Edit paths it doesn't own, merge by hand, or push to `main`. |
| **Reviewer** | An agent session from the other vendor than the PR's author, often the other implementer between tasks | Reviews PRs that are ready (`/code-review` in Claude Code, `/review` in Codex). Recomputes reference vectors independently before the owner sees them. | Fix the code it reviews in the same PR, or review work from its own vendor. |

**Concurrency:** use at most three implementers. More than that mostly produces PRs waiting for review and rebases after every merge. The default is two implementers from different vendors, one Claude Code and one Codex, each reviewing the other's work between its own tasks. Give the critical-path lane to one of them and the most formula-driven lane (day counts, then rates) to the other.

## Setting up a worktree

Enable the shared git hooks once per clone (`git config core.hooksPath .githooks`); every worktree of the clone then uses them. Then, for each task:

1. **Create the worktree and branch.**
   - **Rider Air:** start the session from the Agent Sessions tool window with the worktree execution mode, never local, so two agents never share a working directory. Check where Air puts its worktrees the first time; if it is inside the repository, add that directory to `.gitignore` first, or one agent's worktree shows up as untracked files in every other checkout.
   - **Claude Code CLI:** `claude --worktree m1-05`.
   - **By hand** (any tool), next to the repository:
     ```sh
     git fetch origin
     git worktree add ../Credere-wt/m1-05 -b feat/m1-05-act-act-isda origin/main
     ```
   - A tool's own worktree pool (Kilo Code's, for example) works the same way.
2. **Name the branch** after the task, following CONTRIBUTING.md: `feat/m1-05-act-act-isda`, `docs/m1-01-result-placement`. Rename a generated name before the first push: `git branch -m feat/m1-05-act-act-isda`.
3. **Write `.task-paths`** in the worktree root: the task's owned paths from the brief, one glob per line. `*` also matches `/`, and `{a,b}` lists alternatives, so the paths can be copied from the plan as written:
   ```text
   # M1-05
   src/Credere.Core/DayCounts/ActActIsda.cs
   tests/Credere.Core.Tests/DayCounts/ActActIsda*
   docs/domain/day-counts.md
   ```
   The file is gitignored. In a linked worktree the pre-commit hook refuses to commit without it, and refuses any staged path, added, changed or deleted, that matches none of its globs. A doc section can't be fenced by path, so for a shared doc such as `day-counts.md` the task still edits only its own section.
4. **Build:** `dotnet build Credere.slnx`.
5. **Clean up** after the PR merges: `git worktree remove <path>`, or let the tool remove its own worktree.

Each worktree has its own `bin/` and `obj/`, so builds and tests in different worktrees don't interfere. The NuGet package cache is shared, which is safe.

## Tool setup

### Rider Air

The Air plugin is bundled with Rider 2026.3. Rider detects Claude Code and Codex when they are installed and signed in, and runs each with its own configuration and subscription. Start one session per task. Review an agent's changes in Rider's diff and Local History before the agent opens its PR, and use Code Review notes to send back fixes.

### Claude Code

Reads `CLAUDE.md`, which imports `AGENTS.md`, loads `.claude/rules/` by path, and is guarded by `.claude/settings.json`. Its SessionStart hook switches the session to the agents' GitHub identity when the machine has one ([Agent identity](#agent-identity)). Nothing else to set up.

### Codex

Codex reads `AGENTS.md` only. AGENTS.md §13–§17 therefore hold everything it must follow, and §15 points it to the `.claude/rules/` files. `.codex/config.toml` (workspace-write sandbox with network, on-request approvals, high reasoning effort) and `.codex/rules/credere.rules` (the command allow, prompt and forbid lists) load only when the project is trusted:

- Each worktree is a separate path. In a new worktree session, run `/status` and check that the sandbox is `workspace-write`. If it is not, the worktree isn't trusted: trust it when Codex asks, or add it under `[projects."<path>"]` with `trust_level = "trusted"` in `~/.codex/config.toml`.
- A linked worktree keeps its git metadata in the main clone's `.git/`, outside the worktree. If `git commit` fails with a permission error in the sandbox, add that directory to the writable roots in `~/.codex/config.toml` (user level, because the path is machine-specific):
  ```toml
  [sandbox_workspace_write]
  writable_roots = ["/Users/<you>/repo/Credere/.git"]
  ```

## Task lifecycle

Each task in a milestone plan becomes one GitHub issue, titled with its id (`M1-05: Actual/Actual (ISDA)`) and labelled with the milestone (`m1`) and one status label.

| Status label | Meaning | Set by |
|---|---|---|
| `blocked` | A dependency isn't merged, or an owner decision is open. | Coordinator |
| `ready` | Every dependency is merged and every gating decision is made. | Coordinator |
| `claimed` | An implementer is working on it. | Implementer |
| `in-review` | Its PR is ready for review. | Implementer |
| *(closed)* | Its PR merged. | GitHub, through `Closes #<n>` |

An implementer works through these steps:

1. **Find work.** List the ready tasks with `gh issue list --label m1 --label ready`. Take the one nearest the front of the plan's critical path.
2. **Claim it.** Check that the issue is still `ready` (`gh issue view <n>`). Then run `gh issue edit <n> --remove-label ready --add-label claimed` and `gh issue comment <n> --body "Claimed by <tool>, worktree <name>"`. The `claimed` label is the lock: never start an issue that has it. Then set up the worktree, including `.task-paths` ([Setting up a worktree](#setting-up-a-worktree)).
3. **Write reference vectors first** (financial tasks only). Commit the reference test data and its citations before any implementation. Push, and open a draft PR (`gh pr create --draft`, with `Closes #<n>` in the body). Comment `Vectors ready for review`. A reviewer from the other vendor recomputes the vectors independently. If every vector cites a published source (a worked example from a regulator, central bank or standard, or the published formula it is computed from, with the section) and the recomputation matches exactly, the reviewer comments `Vectors verified` and the author implements; the owner sees the vectors with the code, because financial code needs the owner's approval before it merges. If any vector has no published source, or the recomputation differs, the reviewer sets `awaiting-owner` and the author waits for the owner's `Vectors approved`. Only then is the implementation written. This is the order `.claude/rules/financial-math.md` requires, so reference values can't be fitted to the code.
4. **Implement** inside the task's owned paths, with Conventional Commits. For non-financial tasks, open the draft PR at the first push.
5. **Rebase and check.** Rebase on `origin/main`, then run the [checks](#checks).
6. **Ask for review.** Complete the [PR description](#pr-description-template), run `gh pr ready <n>`, move the issue from `claimed` to `in-review`, and turn on auto-merge ([Merging](#merging)).
7. **After the merge,** the `Unblock tasks` workflow (`.github/workflows/unblock-tasks.yml`) moves every `blocked` issue whose dependencies are all closed as completed, and whose gate is `—`, to `ready`. It reads the `Depends on:` and `Gate:` fields from the first line of the issue body, so keep that line in the brief format. A gated issue moves when the owner comments a decision on it, a line starting with `Decision` (the `Review status` workflow then sets its gate to `—`; write `Partial decision` to answer without clearing it), or when the owner edits the gate or moves the issue by hand; an issue without both fields, or one that depends on a task closed as not planned, is left for the coordinator. The coordinator also comments on open PRs that depend on the merged task, so their authors rebase.

### Agent identity

The agents push, open PRs and comment as the machine account `credere-bot`, so GitHub can tell the owner's approvals from theirs and enforce `.github/CODEOWNERS`. The owner's own terminal and browser stay signed in as the owner. `credere-bot` is a collaborator with write access: it can't change settings or rulesets, and its classic token (`repo` and `read:org`, no `workflow`) can't change `.github/workflows/`.

Once per machine, after the owner has stored the bot's token (in the macOS Keychain as `credere-agents-gh`, or ready to paste):

1. Run `scripts/setup-agent-identity.sh` (in Git Bash on Windows). It signs `gh` in as `credere-bot` in a configuration of its own, `~/.config/gh-credere-bot`, and checks the account's access.
2. Claude Code: start a new session. `.claude/hooks/agent-identity.sh` points `gh` and `git push` at that configuration for the session.
3. Codex: add the `[shell_environment_policy.set]` lines the script prints to `~/.codex/config.toml`, then start a new session.
4. Check from the agent: `gh api user -q .login` prints `credere-bot`.

A machine without this setup keeps working as before, under the owner's account; the signatures still tell the agents apart. Renew the token before it expires and run the script again.

### Working continuously

An implementer doesn't have to stop at each gate. Given a lane (a list of tasks in the milestone plan), it loops:

1. On its own open PRs: implement once the vectors are verified or approved; address review comments.
2. On the other vendor's PRs that wait for review: recompute the vectors independently or review the code, and comment. It never changes their files.
3. Otherwise, with fewer open PRs of its own than the milestone plan's limit (two unless the plan sets another), it claims the next `ready` task in its lane (or any `ready` task when the lane has none), starts a fresh branch from `origin/main` in its worktree, rewrites `.task-paths` for the new task, writes the vectors first and opens a draft PR. When the next task in its lane is blocked only by its own open PR, it may start that task stacked on the open PR (see below).
4. When nothing is actionable, it posts a short status comment on its open PRs and stops.

The open-PR limit keeps unreviewed work and rebases small. A plan raises it only for milestones without financial calculations. Every gate stays in place: vectors before code, cross-vendor checks, the hooks, CI, and the owner's approval of the CODEOWNERS paths. A long session loses detail as its context fills, so the implementer writes a handoff comment on its current PR after every three tasks, and the next task starts in a fresh session.

**Stacked tasks.** If the next task in an implementer's lane depends only on its own open PR, the implementer may claim it before that PR merges: it branches from the open PR's branch, opens a draft PR whose description starts with "Stacked on #<n>", and rebases onto `origin/main` once #<n> merges. At most one stacked PR at a time, and never on another agent's PR, so a review change costs one rebase, not a chain of them.

### Status labels

Every open PR carries exactly one status label that names who acts next. An issue carries `awaiting-owner` while it holds an open question for the owner.

| Label | Means | Set by |
|---|---|---|
| `awaiting-claude` / `awaiting-codex` | That agent must act: recompute vectors, review, re-review, or address findings | The author when a PR needs the other vendor's recomputation or review; a reviewer who leaves findings for the author |
| `awaiting-owner` | The owner must act: approve vectors without a published source or with a mismatch, answer a question, or approve a PR that changes CODEOWNERS paths | A reviewer who approves a PR that changes CODEOWNERS paths, or whose recomputation found no published source or a mismatch; any agent that asks the owner a question |

The agent that acts next replaces the label when it finishes, and sets the reviewer's label again after fixing findings. The owner's actions move the labels by themselves: a `Decision` or `Vectors approved` comment, or an approving review, removes `awaiting-owner`, and a review requesting changes hands the PR back to its author. An approved PR outside the CODEOWNERS paths carries no status label: it merges by itself. When an agent stops (step 4 above), each of its open PRs has exactly one status label. Issues also carry `lane:claude` or `lane:codex` from the plan, so a `ready` issue shows which agent to start.

The owner's views:

| What | GitHub search |
|---|---|
| Waiting for the owner | `repo:ZeppBoy/Credere is:open label:awaiting-owner` |
| Start or continue Claude Code | `repo:ZeppBoy/Credere is:open label:awaiting-claude` and `repo:ZeppBoy/Credere is:issue is:open label:ready label:lane:claude` |
| Start or continue Codex | `repo:ZeppBoy/Credere is:open label:awaiting-codex` and `repo:ZeppBoy/Credere is:issue is:open label:ready label:lane:codex` |

From a terminal: `gh search issues --repo ZeppBoy/Credere --state open --label awaiting-owner` (issues and PRs).

`python3 scripts/flow_metrics.py --days 7` reads the label history and reports where PR time went: hours under each status label, open time with no label, open-to-merge time and the longest waits. Use it to see whether the owner, an agent or a missing label holds work up before changing the process.

The session prompts live in [`prompts/`](prompts/): [`implementer.md`](prompts/implementer.md) for both implementers, and [`coordinator.md`](prompts/coordinator.md) for the coordinator.

**Handoff.** An implementer that stops before finishing (the session ends, the context fills up, or it is blocked) writes a handoff comment on the PR. The comment covers what is done, what comes next, and any open problems. The next session continues from the PR, not from local notes.

## Ownership rules

### Owned paths

Each task lists the paths it may create or change. For example, M1-05 owns `src/Credere.Core/DayCounts/ActActIsda.cs`, `tests/Credere.Core.Tests/DayCounts/ActActIsdaTests.cs`, and the "Actual/Actual (ISDA)" section of `docs/domain/day-counts.md`. An implementer changes nothing else. AGENTS.md §11 requires docs to change together with the code, so owned paths can include named sections of a domain or module doc. The task edits only those sections.

### Serialized files

The files below change only in tasks created for that purpose, never in a fan-out task. Concurrent edits to them either conflict or merge silently into something wrong.

| Files | Why they are serialized | Changed by |
|---|---|---|
| `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `.config/dotnet-tools.json` | Every project builds against them. | Tooling tasks. A new dependency also needs an ADR and owner approval (AGENTS.md §4). |
| `Credere.slnx`, every `*.csproj` | The project graph and its references. | Tooling and contract tasks. |
| `AGENTS.md`, `CLAUDE.md`, `.claude/**`, `.codex/**`, `.githooks/**`, `.github/**`, `CONTRIBUTING.md` | Every agent reads them, or they enforce the rules for every agent. | Owner-approved docs tasks (AGENTS.md §13). |
| `tests/Credere.ArchitectureTests/**` | The boundary rules (AGENTS.md §3). | Owner-approved tasks only. |
| `docs/status.md` | One table of adjacent rows, which conflicts on almost every parallel edit. | The coordinator, after merges. Implementers put status changes in the PR description instead. |
| `docs/open-questions.md`, `docs/adr/**` | Numbered decision records. | Owner-approved docs tasks. Reserve the next number on the issue before writing. |
| `docs/architecture.md`, and the contract parts of `docs/domain/**` and `docs/modules/**` | They define the public contracts. | Contract tasks. An implementer that finds one wrong raises it ([stop conditions](#stop-conditions)). |

### Public contracts

Public signatures are defined in `docs/domain/` and `docs/modules/` and land in contract tasks. A fan-out task implements them as written. Changing a public signature is a separate change, approved by the owner (AGENTS.md §13) and merged before the dependent tasks continue.

## Checks

Before asking for review, each worktree runs the checks in AGENTS.md §11:

```sh
dotnet build Credere.slnx
dotnet test
dotnet format Credere.slnx --verify-no-changes
```

During development, the per-project commands in the AGENTS.md §14 table are enough. The full suite runs on the rebased branch before review. The hooks run their own checks on every commit and push (CONTRIBUTING.md), but they don't replace these.

**Shared machine resources:**

- `docker compose` binds fixed ports (1433, 27017, 4317, 4318, 3100), so only one stack runs per machine. Agents don't start or stop it; the owner or coordinator does.
- Testcontainers picks random ports, so integration tests can run in several worktrees at once. The SQL Server 2022 image runs emulated on Apple Silicon, though, so run at most one integration-test suite at a time (from M2).
- M1 needs no Docker, because `Credere.Core` and `Credere.Shared` are pure.

## Merging

GitHub merges, not a person. The `main` ruleset (`.github/rulesets/main.json`) requires:

- the CI checks `build-and-test`, `format` and `web` (`.github/workflows/ci.yml`);
- the `cross-review` status, set by the `Review status` workflow: success when the other vendor's latest verdict on the head commit is `Verdict: approve` and no `awaiting-owner` label holds the PR, or when the owner approves it. The owner's own PRs need no cross-review;
- the owner's approving review when the PR changes a path in `.github/CODEOWNERS`. A push after that approval dismisses it.

The author turns on auto-merge (`gh pr merge <n> --auto --merge`) when the PR is ready for review, after checking that the ruleset is active (`gh api repos/ZeppBoy/Credere/rules/branches/main -q '.[].type'` lists `required_status_checks`); without it, the author sets `awaiting-owner` and the owner merges. The owner can still merge any PR by hand, bypassing the ruleset, as the repository admin.

- Dependent PRs merge in the order of the milestone plan, because a PR can't pass its checks before the PR it builds on is in `main`.
- A branch doesn't have to be rebased before it merges, but its checks must pass. Rebase when GitHub reports a conflict; the rebase is a new head commit, so the reviewer confirms it with a fresh `Verdict: approve`.
- After a merge, dependent branches rebase (`git fetch origin && git rebase origin/main`) and rerun their checks. A conflict in a path the task doesn't own means an ownership rule was broken somewhere: stop and raise it.
- `main` stays green. CI runs again on `main` after each merge; the coordinator reports a failure on the merged PR.

## Follow-up tasks

An implementer that finds work outside its task opens an issue itself rather than widening its PR:

- Within the milestone's scope, such as a bug, a missing test or a cleanup the plan implies: title `M<n>-F<k>: <summary>` with the next free `k`, labels `m<n>` and the lane of the agent whose owned paths it touches, and a first line `Depends on: <ids or —> · Gate: —`. With no dependency left, label it `ready`, otherwise `blocked`; the workflows move it like any task. Give it owned paths and a "Read first" list, as in the [brief](#task-brief-template).
- A change of scope, a new feature, or anything in AGENTS.md §13: the same, but with `Gate: owner`, labels `blocked` and `awaiting-owner`, and the question for the owner. The owner's `Decision` comment releases it.
- An idea for a later milestone: an issue without a milestone label.

## Stop conditions

On top of AGENTS.md §12, an implementer stops and comments on its issue when:

- the task needs a change outside its owned paths, or in a serialized file;
- a public contract it implements looks wrong or incomplete;
- it needs a type from a task that hasn't merged yet;
- a reference vector can't be sourced the way the plan says;
- a rebase conflicts in a path the task doesn't own.

It then either continues only within its own paths or stops. It never works around the problem by editing someone else's files.

## Task brief template

Each task's issue body is a brief like this. `python3 scripts/plan_issues.py docs/plans/m<n>.md` writes it from the plan, including the "Read first" list: the docs the task owns or names, the ADRs it cites, the docs settled by the contract tasks it depends on in the same lane, and the area rules in `.claude/rules/` whose paths match its owned paths. That list is the minimum context to load; an implementer reads further only when the task needs it, which keeps long sessions clear.

```markdown
## M1-05: Actual/Actual (ISDA)

Milestone plan: docs/plans/m1.md · Depends on: M1-04 (merged) · Gates: none

### Goal
`ActActIsda : DayCountConvention` per docs/domain/day-counts.md §1.

### Read first
- `docs/plans/m1.md`, the row for M1-05
- `docs/domain/day-counts.md`, section "1. Actual/Actual (ISDA)"
- `.claude/rules/financial-math.md`, `.claude/rules/testing.md` (area rules, AGENTS.md §15)

### Owned paths
- src/Credere.Core/DayCounts/ActActIsda.cs
- tests/Credere.Core.Tests/DayCounts/ActActIsdaTests.cs
- docs/domain/day-counts.md, section "1. Actual/Actual (ISDA)"

### Consumes (do not change)
`DayCountConvention` (M1-04).

### References
ISDA 2006 Definitions §4.16(b); ISDA memo ISDA-BS:9951.1 (1998), four worked examples.

### Acceptance
- ≥20 vectors: the 4 published examples plus formula-derived cases, each cited. Verified by the other vendor's recomputation before implementation; the owner approves any vector without a published source.
- FsCheck properties from day-counts.md (zero, non-decreasing, additivity).
- AGENTS.md §11 checks pass on a branch rebased on main.

### Out of bounds
Serialized files (docs/parallel-development.md). `docs/status.md`: report status in the PR instead.
```

## PR description template

```markdown
Closes #<issue>

## Task
<id and one-line goal>

## Changes
<what changed, and why where it isn't obvious>

## Reference sources
<document, section, example number, for each reference case or vector set>

## Checks
<commands run on the rebased branch, with results>

## Status change
<rows of docs/status.md the coordinator should update>

## Decisions needed / handoff
<open questions for the owner, or where a paused task stands>
```

## Adopting this process

The branch that added this section made the repository side operational: AGENTS.md §13–§16, the Codex configuration, the shared git hooks, the PR template, and the task-id branch names in CONTRIBUTING.md. What remains needs the owner, because it touches GitHub or a local clone:

1. Approve this document and the milestone plan, and decide the plan's gating questions.
2. Enable the hooks in each clone: `git config core.hooksPath .githooks`.
3. Create the GitHub labels: `m1` … `m7`, `blocked`, `ready`, `claimed`, `in-review`.
4. Create one issue per task from the milestone plan, using the brief template.
5. In Rider, check that Air detects both Claude Code and Codex, and run one small task with each to confirm the Codex trust and writable-roots settings above.
