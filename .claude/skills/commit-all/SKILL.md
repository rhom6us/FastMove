---
name: commit-all
description: Commit everything to git with clean, concise, atomic commits
disable-model-invocation: true
allowed-tools: Bash(git *), Read, Glob, Grep
---

# Commit All Changes

Commit everything to git with clean and concise messages. Commits MUST ALWAYS be atomic — split up a changeset into multiple commits if need be so each commit represents a single logical change.

## Process

1. Run `git status` (never use `-uall`) and `git diff` (staged + unstaged) to understand all changes.
2. Run `git log --oneline -5` to match the repository's commit message style.
3. Group related changes into atomic commits. Each commit should represent one logical change. If unrelated changes exist, split them into separate commits.
4. For each atomic commit:
   - Stage only the relevant files by name (never `git add -A` or `git add .`).
   - Write a concise commit message (1-2 sentences) focusing on the "why" not the "what".
   - If these changes were made in response to a user prompt, include that prompt in the commit body as `Prompt: (<model name>) <the user's original request>`. For example: `Prompt: (Claude Opus 4.6) add duration so far and ETA to the live terminal output`.
   - Append `Co-Authored-By: Claude Opus 4.6 <noreply@anthropic.com>`.
   - Use a HEREDOC for the message to ensure correct formatting.
5. Run `git status` after all commits to verify a clean working tree.
6. Do NOT commit files that are tooling artifacts (`.claude/`, `stderr.log`, `bash.exe.stackdump`, etc.) unless explicitly asked.
7. Do NOT push to remote unless explicitly asked.
