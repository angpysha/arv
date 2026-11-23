# Data Model: Gate and Init (006)

Нових таблиць немає. Гейт читає модель §4.1 (`review`, `round`) через `ReviewService` з 002.

## Типи в пам'яті (`Arv.Core.Gate`)

### `SimpleCommand`
- `Words: IReadOnlyList<string>` — слова після зняття лапок.
- `Raw: string` — текст сегмента (для повідомлень, обрізаний до 80 символів).

### `LexResult`
- `Commands: IReadOnlyList<SimpleCommand>` у порядку виконання.
- `Unresolvable: string?` — причина (`command substitution`, `eval`, `variable as command`,
  `unterminated quote`, `heredoc`); `null` — розібрано.

### `GatedAction` (абстрактний record)
- `CommitAction(Directory, All, Flags, PrecedingAdds, BlockingSegment, PathLimited, DryRun)`;
  `Directory` — каталог виконання після `cd`/`-C`; `PrecedingAdds: IReadOnlyList<AddReplay(Directory,
  Args)>`.
- `PushAction(Directory, Remote?, Refspec?, DryRun, DisallowedToken?)`.
- `PullRequestAction(Directory, Head?, DryRun)`.
- `TamperAction(Target)` — захищений файл або слово.
- `UnresolvableAction(Reason)` — лише коли сирий текст згадує git/gh/hub і commit/push/pr.
- `DirectoryAction(Path)` — нерозв'язний `cd`/`-C` перед gated-дією.

### `GateDecision`
- `IsOpen: bool`, `Review: string?` (`r_12`), `Round: int?`, `Reason: string?`, `Next: string`.

### `ApprovedState`
- `Review: ReviewId`, `Round: int`, `Tree: string` (40/64 hex), `Status`, `Verdict` — з останнього
  раунду; `null`, якщо рев'ю гілки немає.

### `HookEvent` (`Arv.Cli.Hooks`)
- `ToolName: string?`, `Cwd: string?`, `Texts: IReadOnlyList<string>` (`command`, `input`),
  `Paths: IReadOnlyList<string>` (`file_path`, `path`, `filePath`).

### `InstallResult` (`Arv.Cli.Init`)
- `File: string` (відносний, `/`), `Action: created | updated | unchanged`.

## Переходи рішення

```text
немає gated-дії → пропуск (без git)
gated-дія, чужий репозиторій → пропуск
gated-дія, репозиторій проєкту:
  немає рев'ю/не approved → закрито
  approved: форма недопустима → закрито
            дерево ≠ апрув → закрито
            інакше → відкрито
будь-який виняток → закрито (--hook: код 2)
```
