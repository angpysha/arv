# Contract: `arv gate` і `arv init` (006)

Доповнює [001 contracts/cli.md](../../001-foundation/contracts/cli.md) і `docs/plan.md` §4.3. Формати
TOON/JSON/людський — як у [002 contracts/cli.md](../../002-review-core/contracts/cli.md): TOON, коли stdout не
термінал; `--format json|toon` — глобальна опція перед командою. TOON пише `ToonWriter` з 002 без змін.

## `arv gate`

```text
arv gate                         перевірити поточний стан робочого дерева
arv gate --hook                  хук агента: JSON зі stdin
arv gate --pre-push <remote> <url>   git pre-push: рядки зі stdin
```

Прапорці взаємовиключні; зайвий позиційний аргумент без `--pre-push` — `arv: unexpected argument '<x>'
for 'gate'. Run 'arv gate --help'.` (код 1).

### Без прапорця

Відкрито, якщо `ComputeTree()` (без `.arv/`) дорівнює дереву останнього раунду апрувленого рев'ю поточної
гілки (FR-001, FR-004).

TOON:

```text
gate: open
review: r_12
round: 2
next: Approved. Commit without changing files.
```

```text
gate: closed
review: r_12
round: 2
reason: files changed since review r_12 round 2 was approved.
next: "Run arv submit -m <summary>, then wait for the verdict."
```

- `review`, `round` присутні, коли рев'ю знайдено; `reason` — лише для `closed`.
- JSON: `{"gate":"closed","review":"r_12","round":2,"reason":"…","next":"…"}`; відсутні поля — `null`.
- Людський: `Gate open: r_12 round 2 is approved.` / `Gate closed: <reason>` і рядок `Next: <next>`.
- Коди: 0 відкрито, 2 закрито, 1 помилка (`arv: …` у stderr, як у 001).

### `--hook`

Вхід — JSON-об'єкт (FR-006): `tool_name`/`toolName`, `tool_input` (об'єкт) або `toolArgs` (JSON-рядок
чи об'єкт), `cwd`. Аналізуються `command`, `input` і `file_path`/`path`/`filePath` (FR-007).

Вихід (R-OUT-1):

| Рішення | stdout | stderr | Код |
|---|---|---|---|
| пропуск | порожній | порожній | 0 |
| відмова | один рядок JSON (нижче) + `\n` | `arv gate: <reason> Next: <next>` + `\n` | 2 |
| будь-яка помилка | як відмова з `reason = the arv gate failed: <msg>.` | те саме | 2 |

```json
{"permissionDecision":"deny","permissionDecisionReason":"arv gate: <reason> Next: <next>","hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"deny","permissionDecisionReason":"arv gate: <reason> Next: <next>"}}
```

`--format` на `--hook` не впливає.

### `--pre-push <remote> <url>`

stdin — рядки `<local ref> <local sha> <remote ref> <remote sha>` (`\r\n` допустимі). Правило — FR-032.
Пропуск — код 0, нічого не друкується. Закрито — код 2, у stderr по рядку на закритий ref:
`arv gate: <remote ref>: <reason> Next: <next>`. Помилка — код 1 (`arv: …`); git відхиляє push за будь-якого
ненульового коду.

### Причини (`reason`) і `next`

| Ситуація | `reason` | `next` |
|---|---|---|
| немає рев'ю гілки | `no review for branch '<b>'.` | `Run arv submit -m <summary>, then wait for the verdict.` |
| вердикт `pending` | `review r_N round M is waiting for a verdict.` | `Wait for the human verdict (arv show r_N), then retry.` |
| `changes_requested` | `review r_N round M has changes requested.` | `Fix the open threads, then run arv submit -m <summary>.` |
| рев'ю `closed` | `review r_N is closed.` | `Run arv submit -m <summary> to start a new review.` |
| знімок ≠ апрув | `files changed since review r_N round M was approved.` | `Run arv submit -m <summary>, then wait for the verdict.` |
| передбачене дерево коміту ≠ апрув | `the commit would contain changes that are not in the approved state of review r_N round M.` | `Stage only approved files (git add -A for all of them, or git add <files> for part), then commit.` |
| commit зі шляхами / `-o -i -p --interactive --pathspec-from-file` | `path-limited or interactive commits bypass the review.` | `Stage the approved files first (git add -A, or git add <files>), then run git commit -m <message>.` |
| сегмент перед commit | `'<segment>' runs before git commit and may change files.` | `Run git commit as a separate command.` |
| `git add -p/-i/-e` перед commit | `interactive git add cannot be checked.` | `Use git add -A, then commit.` |
| форма push | `this git push form is not allowed: <token>.` | `Push only the current branch: git push [<remote>] [<branch>].` |
| `HEAD` ≠ апрув (push, PR) | `HEAD contains changes that are not in the approved state of review r_N round M.` | `Commit only approved changes, or submit a new round.` |
| PR: `HEAD` ≠ `@{u}` / немає upstream | `HEAD is not pushed to its upstream; the pull request would show other changes.` | `Push the approved commit first, then create the pull request.` |
| PR: `--head` іншої гілки | `pull requests from another branch ('<h>') are not allowed.` | `Create the pull request from the current branch.` |
| нерозбірна команда | `cannot analyse this command safely (<why>).` | `Run git commit, git push or gh pr create as a plain command.` |
| `cd`/`-C` нерозв'язний | `cannot resolve the directory '<p>'.` | `Run the command from the repository directory.` |
| від'єднаний `HEAD` | `HEAD is detached.` | `Switch to the reviewed branch.` |
| немає комітів | `repository has no commits.` | `Create an initial commit first.` |
| захищений файл | `arv protects agent hook configuration ('<file>').` | `Ask the human to change hook settings.` |
| `disableAllHooks` / `core.hooksPath` у команді | `arv protects agent hook configuration ('<word>').` | `Ask the human to change hook settings.` |
| збій гейта | `the arv gate failed: <msg>.` | `Fix the problem or ask the human.` |

`<why>`: `command substitution`, `eval`, `variable as command`, `unterminated quote`, `heredoc`,
`GIT_DIR override`, `unresolved alias '<a>'`.

## `arv init`

```text
arv init [--git-hook]
```

Дії (FR-026…FR-031), у такому порядку:

| Файл | Що | Дія |
|---|---|---|
| `.arv/` | `ArvStore.Open` (каталог, `.gitignore`, база) | `created` / `unchanged` |
| `.gitignore` | блок `# arv:begin` … `# arv:end` | `created` / `updated` / `unchanged` |
| `.claude/settings.json` | запис `PreToolUse` | те саме |
| `.github/hooks/arv.json` | файл цілком (`contracts/hook-files.md`) | те саме |
| `AGENTS.md` | блок `<!-- arv:begin -->` … `<!-- arv:end -->` | те саме |
| `<hooks dir>/pre-push` | лише з `--git-hook` | те саме |

TOON:

```text
init: ok
files[6]{file,action}:
  .arv/,created
  .gitignore,updated
  .claude/settings.json,created
  .github/hooks/arv.json,created
  AGENTS.md,created
  .git/hooks/pre-push,created
warnings[1]{message}:
  arv is not on PATH; agent hooks call arv from PATH and will not block without it.
next: "Restart agent sessions and trust this folder in Copilot (it loads repository hooks only in trusted folders), then run arv submit -m <summary>."
```

- Шляхи у виводі відносні до кореня робочого дерева, з `/`.
- `warnings` — таблиця з одним полем `message` (наявний `ToonWriter.Table`; без попереджень — `warnings: []`); JSON — `{"init":"ok","files":[{"file":…,
  "action":…}],"warnings":[…],"next":"…"}`.
- Людський: рядок на файл `<action padded> <file>`, далі `Warning: …`, `Next: …`.

Помилки (код 1, жоден файл після помилкового не змінюється; попередні лишаються змінені й перелічені в
stderr не треба — повторний запуск ідемпотентний):

| Ситуація | stderr |
|---|---|
| поза репозиторієм | `arv: not inside a git work tree.` (001) |
| невалідний JSON | `arv: cannot update '<file>': invalid JSON (<message>); fix it and run arv init again.` |
| `hooks`/`PreToolUse` не того типу | `arv: cannot update '<file>': '<key>' is not <an object/an array>.` |
| чужий `pre-push` | `arv: '<path>' already exists and was not installed by arv; add 'arv gate --pre-push "$@"' to it manually.` |
| запис не вдався | `arv: cannot write '<file>': <message>.` |
