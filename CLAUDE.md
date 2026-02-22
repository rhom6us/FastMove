# Project Instructions

## Markdown

Always use the [GitHub Flavored Markdown Spec](https://github.github.com/gfm/) for all markdown files.

## MCP Tools

YOU MUST always prefer MCP tools over bash commands when available (filesystem MCPs over cat/ls/find, etc.).

## Testing

Always adhere to Test-Driven Development (TDD): write failing tests first, then implement the minimal code to make them pass, and refactor as needed. Every new feature or behavior change must have corresponding test coverage.

## Commits

YOU MUST always commit work upon completion of a task. Commits MUST BE atomic — break them up if necessary so each commit represents a single logical change.

## Running FastMove

When asked to run FastMove, launch it via the terminal and watch stderr for exceptions. If an exception is encountered:

1. Attempt to replicate it with a failing test (max 3 attempts).
2. Fix the problem.
3. Iterate until the program runs successfully.
