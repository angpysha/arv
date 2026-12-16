# arv

A local review step between a coding agent and a human. Think of it as a pull request that happens
before the commit: the agent submits its work, you comment on lines and give a verdict in a browser,
the agent fixes the threads and submits the next round. Until you approve, the agent cannot commit,
push or open a pull request.

Everything runs locally: one native binary, a SQLite file in the repository, a UI on `127.0.0.1`.
No cloud services, no accounts, and the UI makes no requests outside the local daemon.

> **Status: MVP.** Verified end to end on macOS (arm64) with Claude Code. Windows x64 is supported
> by design and checked by CI; Linux is not blocked but not tested. Expect rough edges.

## How it works

1. The agent runs `arv submit -m "<summary>"`. arv snapshots the work tree (without touching your
   index or branch) and records it as a new round of the branch's review. The diff is taken from the
   merge base with the target branch (default `main`).
2. You run `arv serve`, open the review in the browser, comment on lines and choose
   **Approve** or **Request changes**. Markdown files can be read rendered, with a Diff/Preview toggle.
3. The agent waits with `arv wait`, reads the threads, fixes them, answers with `arv reply` and
   submits again.
4. After approval the agent commits exactly the approved state.

The gate is an agent hook (`PreToolUse`) that runs `arv gate --hook` before shell commands. It blocks
`git commit` unless the commit tree and the work tree match the approved round, and `git push` /
`gh pr create` unless `HEAD` matches it. Commands it cannot analyse safely are denied rather than
allowed. An optional git `pre-push` hook covers pushes made outside the agent.

Supported agents: Claude Code (`.claude/settings.json`) and GitHub Copilot — VS Code agent mode and
Copilot CLI (`.github/hooks/arv.json`). Copilot CLI loads repository hooks only in a trusted folder,
so trusting the folder is part of the gate there.

## Install

Beta builds for macOS (arm64) and Windows (x64) are attached to
[GitHub releases](../../releases): download the archive for your platform, check it against
`SHA256SUMS`, unpack it and put `arv` (`arv.exe`) on your `PATH`. The binaries are not signed yet:
on macOS, clear the quarantine flag with `xattr -d com.apple.quarantine arv`; on Windows,
SmartScreen may ask for confirmation.

### As a .NET tool

The same native builds are published as the `arv` .NET tool in this repository's GitHub Packages.
It needs the .NET SDK 10 or later (only to install; the tool itself is a native binary), and
GitHub Packages requires a [personal access token](https://github.com/settings/tokens) with the
`read:packages` scope even for public packages:

```bash
dotnet nuget add source https://nuget.pkg.github.com/angpysha/index.json --name arv \
  --username <your-github-user> --password <token> --store-password-in-clear-text
dotnet tool install --global arv --prerelease
```

The tool lands in `~/.dotnet/tools` (`%USERPROFILE%\.dotnet\tools` on Windows), which must be on the
`PATH` the agent's shell sees. Update with `dotnet tool update --global arv --prerelease`.

## Build from source

Requirements:

- [.NET SDK 11.0.100](https://dotnet.microsoft.com/download) or later (see `global.json`)
- Node.js 24 and npm (the UI is built and embedded into the binary at publish time)
- `git` on `PATH`
- Native AOT toolchain: Xcode command line tools on macOS, the "Desktop development with C++"
  workload on Windows

```bash
dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out/arv
```

Use `-r win-x64` on Windows. The result is a single executable, `out/arv/arv` (`arv.exe` on
Windows). Put it on your `PATH`, for example:

```bash
ln -s "$PWD/out/arv/arv" ~/.local/bin/arv
```

The hooks call `arv` from `PATH`, so it has to be reachable from the agent's shell.

## Quick start

In the repository you want to review:

```bash
arv init
```

This creates `.arv/`, adds the arv block to `.gitignore` and `AGENTS.md` (instructions for the agent)
and installs the agent hooks. Commit those files. Add `--git-hook` to also install the `pre-push` hook.

Then start the UI and leave it running:

```bash
arv serve --open
```

Ask your agent to make a change. Following `AGENTS.md`, it submits the change, waits for your verdict
and commits only after you approve.

## Commands

| Command | What it does |
|---|---|
| `arv init [--git-hook]` | Set up arv and the agent hooks in this repository |
| `arv serve [--port N] [--open]` | Run the review UI and API on `127.0.0.1` (default port 7878) |
| `arv submit -m <summary> [--target <branch>]` | Snapshot the work tree as a new review round |
| `arv show [<review-id>]` | Print the latest round, verdict and open threads |
| `arv wait [<review-id>] [--timeout <s>]` | Block until the verdict: exit 0 approved, 2 changes requested, 3 timed out |
| `arv reply <thread-id> -m <text> [--fixed]` | Answer a thread as the agent |
| `arv gate` | Check whether the current state is approved |

Output for agents is [TOON](https://github.com/toon-format/toon) when stdout is not a terminal;
pass `--format json` (before the command) for JSON. Run `arv <command> --help` for details.

## Data

Each work tree has its own `.arv/` directory with `arv.db` (SQLite, WAL). The database and the
daemon's `daemon.json` are git-ignored. The CLI reads the database directly, so the gate works whether
or not `arv serve` is running.

## Development

```bash
dotnet test                 # .NET tests
cd web && npm ci && npm test   # UI tests
```

`ARV_PUBLISH_TEST=1 dotnet test` also runs the Native AOT publish tests.

Performance tests are separate from the unit tests and are skipped unless enabled:
`ARV_PERF_TEST=1 dotnet test tests/Arv.Performance.Tests` (builds a Native AOT binary for the gate and
startup checks; `ARV_PERF_BINARY=<path>` reuses an existing one).

Concurrency tests (parallel threads and processes racing on one repository) are not repeatable, so they
are separate too: `ARV_CONCURRENCY_TEST=1 dotnet test tests/Arv.Concurrency.Tests`.

CI scans the whole history for secrets with [gitleaks](https://github.com/gitleaks/gitleaks)
(config: `.gitleaks.toml`). To check locally before each commit, add a `.git/hooks/pre-commit`
that runs `gitleaks git --pre-commit --staged --redact`. Design decisions and specs
live in `docs/plan.md` and `specs/` (in Ukrainian). This repository reviews its own changes with arv.

## License

[MIT](LICENSE)
