#!/usr/bin/env bash
# SessionStart hook: on a machine where scripts/setup-agent-identity.sh has signed the agents in
# as credere-bot, make gh and git push in this Claude Code session act as credere-bot. The
# owner's own terminal keeps the owner's account. Without that setup it changes nothing.
dir="$HOME/.config/gh-credere-bot"
[ -n "${CLAUDE_ENV_FILE:-}" ] && [ -f "$dir/hosts.yml" ] || exit 0
if command -v cygpath >/dev/null 2>&1; then dir=$(cygpath -m "$dir"); fi
{
  echo "export GH_CONFIG_DIR='$dir'"
  echo "export GIT_CONFIG_COUNT=2"
  echo "export GIT_CONFIG_KEY_0='credential.https://github.com.helper'"
  echo "export GIT_CONFIG_VALUE_0=''"
  echo "export GIT_CONFIG_KEY_1='credential.https://github.com.helper'"
  echo "export GIT_CONFIG_VALUE_1='!gh auth git-credential'"
} >> "$CLAUDE_ENV_FILE"
exit 0
