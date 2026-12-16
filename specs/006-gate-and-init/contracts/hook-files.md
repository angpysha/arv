# Contract: файли, які пише `arv init`

Канонічний вміст. Тести порівнюють його байтово (з урахуванням кінців рядків наявного файлу, R-INIT-1).

## `.claude/settings.json` (Claude Code; Copilot теж читає)

Запис, що додається в `hooks.PreToolUse` (інші ключі файлу зберігаються):

```json
{
  "matcher": "Bash|PowerShell|Monitor|Edit|Write|MultiEdit|NotebookEdit",
  "hooks": [
    {
      "type": "command",
      "command": "arv gate --hook",
      "timeout": 30
    }
  ]
}
```

Новий файл:

```json
{
  "hooks": {
    "PreToolUse": [
      { …запис вище… }
    ]
  }
}
```

Наш запис — той, у чиєму `hooks[]` є `command`, що після обрізання пробілів починається з `arv gate --hook`.

## `.github/hooks/arv.json` (Copilot CLI, VS Code)

Файл належить `arv` цілком і перезаписується канонічним вмістом:

```json
{
  "version": 1,
  "hooks": {
    "PreToolUse": [
      {
        "type": "command",
        "bash": "if ! command -v arv >/dev/null 2>&1; then printf '%s\\n' '<DENY>'; echo 'arv gate: arv is not on PATH. Next: Install arv or ask the human.' >&2; exit 0; fi; arv gate --hook; rc=$?; [ $rc -eq 2 ] && exit 0; exit $rc",
        "powershell": "if (-not (Get-Command arv -ErrorAction SilentlyContinue)) { Write-Output '<DENY>'; [Console]::Error.WriteLine('arv gate: arv is not on PATH. Next: Install arv or ask the human.'); exit 0 }; arv gate --hook; if ($LASTEXITCODE -eq 2) { exit 0 }; exit $LASTEXITCODE",
        "timeoutSec": 30
      }
    ]
  }
}
```

`<DENY>` — JSON-відмова з `contracts/cli.md` з причиною `arv gate: arv is not on PATH. Next: Install arv or
ask the human.` (одинарних лапок у ньому немає, тож він безпечно стоїть в одинарних лапках і sh, і
PowerShell).

Код 2 від `arv` (відмова з JSON у stdout) обидва рядки перетворюють на 0: Copilot CLI ≥ 1.0.113 за коду 2
блокує, але показує агенту лише `hook exited with code 2`, а `permissionDecisionReason` — тільки за коду 0
(жива перевірка 2026-11-23). Copilot 1.0.34 і VS Code читають той самий JSON за коду 0. Інші коди
проходять без змін. `.claude/settings.json` лишається з `arv gate --hook` (код 2) для Claude Code.

## `AGENTS.md` (блок)

```markdown
<!-- arv:begin -->
## Code review with arv

This repository gates commits, pushes and pull requests on human review through `arv`.

1. When a change is ready, run `arv submit -m "<summary>"`.
2. Wait for the verdict with `arv show` (or `arv wait`). Fix every open thread, reply with
   `arv reply <thread> -m "<text>"`, and submit again.
3. After approval, commit exactly the approved files without editing anything:
   `git add -A && git commit -m "<message>"`, then `git push` and `gh pr create`. If the human asked
   to commit only some of them, stage just those: `git add <files> && git commit -m "<message>"`.
4. `arv gate` tells you whether the current state is approved. The agent hooks block any commit,
   push or pull request that does not match the approved state; do not try to work around them and do
   not edit `.claude/settings*.json`, `.github/hooks/` or `.github/copilot/settings*.json`.
<!-- arv:end -->
```

Без файлу — створюється з одним блоком; з файлом без блоку — блок дописується в кінець через порожній рядок.

## `.gitignore` (блок)

```gitignore
# arv:begin
/.arv/arv.db
/.arv/arv.db-wal
/.arv/arv.db-shm
/.arv/daemon.json
# arv:end
```

## `pre-push`

```sh
#!/bin/sh
# arv:pre-push (installed by arv init --git-hook; remove this file to disable)
exec arv gate --pre-push "$@"
```

Тека: `git rev-parse --path-format=absolute --git-path hooks` (враховує `core.hooksPath` і спільний
git-каталог worktree). Unix — режим `0755`. Кінці рядків — завжди `\n` (sh у git for Windows їх
приймає, `\r` ламає shebang).
