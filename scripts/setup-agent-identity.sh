#!/usr/bin/env bash
# One-time setup per machine (macOS, Linux, or Git Bash on Windows): signs the coding agents in to
# GitHub as credere-bot, in a gh configuration of their own, so that the owner's own gh and git
# stay signed in as the owner. docs/parallel-development.md, "Agent identity", explains the rest.
#
# Usage: scripts/setup-agent-identity.sh
# The token comes from the macOS Keychain item "credere-agents-gh" (account credere-bot) if it
# exists; otherwise the script asks for it. It never prints the token.
set -euo pipefail

repo="ZeppBoy/Credere"
dir="$HOME/.config/gh-credere-bot"
mkdir -p "$dir"
chmod 700 "$dir"

token=""
if command -v security >/dev/null 2>&1; then
  token=$(security find-generic-password -a credere-bot -s credere-agents-gh -w 2>/dev/null || true)
fi
if [ -z "$token" ]; then
  read -r -s -p "credere-bot token: " token
  echo
fi

# --insecure-storage keeps the token in $dir/hosts.yml (mode 600) rather than the system keyring,
# because sandboxed agent commands (Codex) may not reach the keyring. The token can push only to
# this repository, cannot change workflows, and expires.
printf '%s\n' "$token" | GH_CONFIG_DIR="$dir" gh auth login --hostname github.com --with-token --insecure-storage
token=""
chmod 600 "$dir/hosts.yml"

login=$(GH_CONFIG_DIR="$dir" gh api user -q .login)
push=$(GH_CONFIG_DIR="$dir" gh api "repos/$repo" -q .permissions.push)
admin=$(GH_CONFIG_DIR="$dir" gh api "repos/$repo" -q .permissions.admin)
echo "Signed in as $login: push $push, admin $admin."
if [ "$login" != "credere-bot" ] || [ "$push" != "true" ] || [ "$admin" != "false" ]; then
  echo "Expected credere-bot with push access and no admin access. Check the token and the invitation." >&2
  exit 1
fi

native="$dir"
if command -v cygpath >/dev/null 2>&1; then native=$(cygpath -m "$dir"); fi

cat <<MSG

Claude Code: nothing more to do. The SessionStart hook in .claude/settings.json uses this
identity in every new session in this repository.

Codex: add these lines to ~/.codex/config.toml (merge them into an existing
[shell_environment_policy] table if there is one), then start a new Codex session:

[shell_environment_policy.set]
GH_CONFIG_DIR = "$native"
GIT_CONFIG_COUNT = "2"
GIT_CONFIG_KEY_0 = "credential.https://github.com.helper"
GIT_CONFIG_VALUE_0 = ""
GIT_CONFIG_KEY_1 = "credential.https://github.com.helper"
GIT_CONFIG_VALUE_1 = "!gh auth git-credential"

These lines apply to Codex in every repository on this machine; credere-bot can reach only
$repo, so remove them while Codex works elsewhere.
MSG
