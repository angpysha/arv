---
description: "Task list for 006-gate-and-init"
---

# Tasks: Gate and Init

**Input**: Design documents from `specs/006-gate-and-init/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: обов'язкові (принцип VII, SC-001…SC-007). Тести пишуться разом з кодом або першими. Моків
git немає: лише `TempGitRepo` і bare-remote у тимчасових теках. Жоден тест не запускає `arv init` чи
хуки в робочому дереві проєкту.

**Organization**: `[P]` — задачу можна віддати окремому субагенту паралельно: інші файли, без
залежності від незавершених задач. Рядки в `src/Arv.Cli/Commands/CommandRegistry.cs` додає лише
оркестратор (T009, T012).

**Межі (кожному субагенту)**: не змінювати наявні файли `src/Arv.Core/**` (лише нові в
`src/Arv.Core/Gate/`), `ConsoleIo.cs`, `CommandContext.cs`, `Dispatcher.cs`, `ToonWriter.cs`,
`NextHints.cs`, `tests/**/TestSupport/ArvProcess.cs`, `TempGitRepo.cs`; файли 003/005 не чіпати.
Нових NuGet-пакетів немає. Без `Regex`, рефлексії, серіалізатора без source generator.

**Платформа (кожному субагенту)**: перевірка лише на macOS, а код MUST враховувати Windows:
`Path.Combine`/`Path.GetFullPath`, без жорстко заданого `/` у шляхах ОС; `git.exe` (уже в `Git`);
`\r\n` у stdin і виводі; `StringComparison.Ordinal`/`OrdinalIgnoreCase` і `CultureInfo.InvariantCulture`;
гілки `OperatingSystem.IsWindows()`; шляхи з пробілами. Windows-only тести — `Assert.Inconclusive` на
інших ОС; тести, яким потрібен `sh`, на Windows — `Assert.Inconclusive`. Не стверджувати, що Windows
працює.

## Format: `[ID] [P?] [Story] Description`

## Phase 1: Setup

- [X] T001 Базова точка: `dotnet build Arv.slnx -p:ArvSkipWeb=true` і `dotnet test -p:ArvSkipWeb=true` на гілці worktree — 0 попереджень, зафіксувати кількість тестів

## Phase 2: Foundational (блокує історії)

- [X] T002 [P] `src/Arv.Core/Gate/ShellLexer.cs` + `tests/Arv.Core.Tests/ShellLexerTests.cs` (R-LEX-1, data-model `SimpleCommand`/`LexResult`): лапки `'…'`/`"…"` (у подвійних — `\"`, `\\`, `\$`, `` \` ``), `\` поза лапками, бектик PowerShell як екранування лише коли рядок виглядає як PowerShell (`-Command`/`pwsh` контекст передає аналізатор параметром `LexMode.Posix|PowerShell|Cmd`); роздільники `;`, `&&`, `||`, `|`, `&` (не в `2>&1`, `&>`), `\n`, `\r\n`, `(`, `)`; редиректи (`>`, `>>`, `<`, `2>`, `&>`) з цільовим словом відкидаються зі слів команди; `Unresolvable` для `$(`, sh-бектик-підстановки, `<<` (heredoc), незакритої лапки; `$VAR` у слові лишається літералом `$VAR` (аналізатор вирішує). Тести: ≥ 30 випадків, зокрема `\r\n`, PowerShell `;`, `cmd /c` рядок, `a;b`, `"a; b"`, `2>&1`
- [X] T003 `src/Arv.Core/Gate/GatedAction.cs`, `CommandAnalyzer.cs`, `ProtectedPaths.cs` + `tests/Arv.Core.Tests/CommandAnalyzerTests.cs` (FR-013…FR-020, FR-024, FR-025, R-LEX-1; залежить від T002). API: `CommandAnalyzer.Analyze(string text, string cwd, Func<string, IReadOnlyDictionary<string,string>> aliasResolver) → IReadOnlyList<GatedAction>`; відстежує каталог (`cd <літерал>` відносно поточного, `cd` без аргументу/`~`/`-`/`$…` → `DirectoryAction`), префікси (`VAR=val`, `env [-i] [-u X] [K=V]`, `command`, `exec`, `nohup`, `time`, `sudo [-u x]`, `nice [-n N]`, `timeout [opts] N`, `xargs [opts]`, `&`), рекурсія в `bash|sh|zsh|dash|ksh -c <s>` (також `-lc`, `-ec`), `pwsh|powershell[.exe] -c|-Command|-command <s>`, `cmd[.exe] /c|/k <s>`; програма — базове ім'я (роздільники `/` і `\`) без регістру й без `.exe/.cmd/.bat/.com`; глобальні опції git (`-C <p>` змінює каталог, `-c k=v` з аліасами `alias.X`, `--no-pager`, `-p`, `--paginate`, `-P`, `--bare`, `--no-replace-objects`, `--literal-pathspecs`, `--glob-pathspecs`, `--noglob-pathspecs`, `--icase-pathspecs`, `--namespace[=]`, `--exec-path[=]`; `--git-dir`, `--work-tree`, `GIT_DIR=`, `GIT_WORK_TREE=` → Unresolvable `GIT_DIR override`); точна підкоманда; аліаси лише для підкоманд поза переліком вбудованих (`add status diff log show …`), `!`-аліас → аналіз тіла як команди, цикл/невідомий → Unresolvable `unresolved alias`; розгортання коротких прапорців; commit: `-a/--all`, шляхи після `--` або позиційні → `PathLimited`, `-o -i -p --only --include --patch --interactive --pathspec-from-file` → `PathLimited`, `--dry-run`, `-m/-F/-C/-c/--author/--date/--fixup/--squash/-t` з аргументами; `PrecedingAdds` (лише `git add` у тому ж ланцюжку `&&`/`;` перед commit, з каталогом), інший сегмент перед commit, крім `git status|diff|log|show` і `cd`, → `BlockingSegment`; push: remote/refspec/прапорці за plan.md «Ключові рішення 6», невідомий прапорець → `DisallowedToken`; `gh pr create`/`hub pull-request` з `--head/-H`, `--dry-run`; tamper за `ProtectedPaths` (FR-025: нормалізований текст з `/`, слова `disableAllHooks`, `core.hooksPath`; читальні програми — перелік з FR-025); fail-closed FR-020 (`eval`, змінна як програма/підкоманда теж Unresolvable). Таблиця ≥ 40 команд (SC-003): усі приклади з spec US1-5, edge cases, Windows-форми (`git.exe commit`, `GIT COMMIT`, `C:\Program Files\Git\cmd\git.exe commit`, `pwsh -Command "git commit -m x"`, `cmd /c "git push"`), хибні позитиви (`echo "git commit"`, `git log --grep commit`, `git commit-tree`, `grep -r "git push" .`) → дій немає
- [X] T004 [P] `src/Arv.Core/Gate/TreeNormalizer.cs`, `ApprovalLookup.cs`, `ProjectScope.cs` + `tests/Arv.Core.Tests/TestSupport/GateRepo.cs` + `tests/Arv.Core.Tests/TreeNormalizerTests.cs`, `ApprovalLookupTests.cs`, `ProjectScopeTests.cs` (R-TREE-1, R-SCOPE-1, plan «Ключові рішення 4»). `TreeNormalizer.WithoutArv(repo, git, treeish)`, `PredictCommitTree(repo, git, IReadOnlyList<AddReplay>, bool all)` (TempIndex-копія; кожен `git add` з тими самими аргументами і `GIT_INDEX_FILE`, cwd = каталог replay; `-a` → `add -u`; потім `WithoutArv`); `ApprovalLookup.Find(repo, git, branch) → ApprovedState?` (без `.arv/arv.db` — `null` і `.arv/` не створюється); `ProjectScope.IsProjectRepo(git, projectDir, targetDir)` через `--git-common-dir`. `GateRepo`: `TempGitRepo` + гілка `feature` + `ReviewService.Submit` + `SetVerdict(Approved)`. Тести: застейджений `EVIL` при робочому дереві `APPROVED` → передбачене ≠ знімок; `.arv/.gitignore` у коміті нормалізується; справжній `.git/index` байтово не змінюється (хеш до/після); linked worktree — той самий проєкт; чужий репо — ні; каталог поза git
- [X] T005 [P] `src/Arv.Cli/Hooks/HookInput.cs`, `HookResponse.cs` + `tests/Arv.Cli.Tests/HookInputTests.cs` (FR-006…FR-008, R-OUT-1): `HookInput.Parse(ReadOnlySpan<byte>)` — UTF-8 з/без BOM, `JsonDocument`; `tool_name|toolName`, `tool_input` (об'єкт) або `toolArgs` (рядок JSON чи об'єкт), `cwd`; збирає `command`, `input` (рядки) і `file_path|path|filePath`; невалідний JSON/не об'єкт → `FormatException`. `HookResponse.Deny(reason, next) → (stdout, stderr)` — рівно форма з contracts/cli.md (`Utf8JsonWriter`, `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, один рядок + `\n`). Тести: payload Claude (`Bash`, `Edit`, `Monitor`), Copilot camelCase (`toolArgs` рядок), PascalCase від Copilot, VS Code `run_in_terminal`, `write_bash.input`, CRLF, BOM, екранування лапок і кирилиці у reason

## Phase 3: User Stories 1, 2, 5 — гейт commit/push/PR і `arv gate` (P1, P2) 🎯 MVP

- [X] T006 [US1] [US2] `src/Arv.Core/Gate/GateDecision.cs`, `GateReasons.cs` (тексти з contracts/cli.md), `GateEvaluator.cs` + `tests/Arv.Core.Tests/GateEvaluatorCommitTests.cs`, `GateEvaluatorPushTests.cs` (FR-001…FR-004, FR-011…FR-017, FR-023; залежить від T003, T004). Методи: `EvaluateWorkTree(repo, git)`, `Evaluate(repo, git, GatedAction)`; порядок перевірок — plan «Ключові рішення 5»; detached/без комітів → закрито. Тести на реальному git для кожного рядка таблиці причин, US1-1…5, US2-1…4: `git add -A && git commit` після апруву — відкрито; `commit -am` з новим неіндексованим файлом — закрито; `commit a.txt` — закрито; push простих форм — відкрито після коміту апрувленого стану; `--tags`, `--all`, `--delete`, `other:main` — закрито; PR без upstream / `HEAD≠@{u}` / `--head other` — закрито; з upstream (bare-remote) — відкрито; пошкоджений `.arv/arv.db` (сміття замість SQLite) → закрито з поясненням, без винятку назовні (FR-003)
- [X] T007 [US4] `src/Arv.Core/Gate/PrePushEvaluator.cs` + `tests/Arv.Core.Tests/PrePushEvaluatorTests.cs` (FR-032, R-PUSH-1; залежить від T004 і `GateReasons` з T006). `Evaluate(repo, git, remote, IEnumerable<string> lines) → IReadOnlyList<(string RemoteRef, GateDecision)>`; рядки з `\r`; видалення — пропуск; без нових комітів — пропуск; `HEAD` → поточна гілка; тег/sha з новими комітами → гілка з `for-each-ref --points-at`, інакше закрито. Тести з bare-remote: апрувлена гілка, неапрувлена, тег на опублікований коміт, видалення, два ref-и (один закритий → закрито)
- [X] T008 [US1] [US2] Каталог дії і ланцюжок хука в `src/Arv.Core/Gate/GateEvaluator.cs` (метод `EvaluateHookText(git, projectDir, cwd, text) → GateDecision`): `CommandAnalyzer` з aliasResolver на `git config --get-regexp ^alias\.` (у каталозі дії, лише за потреби); швидкий шлях без git для порожнього результату; `DirectoryAction`/неіснуючий каталог → закрито; `ProjectScope` → чужий репо пропуск; репозиторій проєкту без `.arv` → «no review»; перша відмова виграє. `EvaluateHookPaths(...)` для FR-024 (відносно кореня репозиторію проєкту; `.git/hooks/pre-push` і `core.hooksPath`). Тести в `tests/Arv.Core.Tests/GateEvaluatorHookTests.cs`: швидкий шлях не створює `.arv/` і не запускає git (`Git` з порожнім `PATH` у тесті — пропуск без помилки), `cd sub && git -C .. commit`, аліас з `git config alias.ci commit`, worktree проєкту, чужий репо, Edit на `.claude/settings.json`, `echo '{"disableAllHooks":true}' > .claude/settings.local.json`, `cat .claude/settings.json` — пропуск
- [X] T009 [US1] [US2] [US5] `src/Arv.Cli/Commands/GateCommand.cs`, `src/Arv.Cli/Output/GateOutput.cs` + рядок `new GateCommand(),` у `CommandRegistry.cs` (оркестратор) + `tests/Arv.Cli.Tests/GateCommandTests.cs` (FR-004, FR-005, FR-008…FR-010, FR-032, contracts/cli.md; залежить від T005…T008). Конструктор `GateCommand(Func<Stream>? stdin = null, Func<string, string?>? environment = null)`; `--hook`: увесь шлях у `try/catch (Exception)` → `HookResponse.Deny("the arv gate failed: …")`, код 2; stdin ≤ 1 MiB; `--format` ігнорується; `--pre-push <remote> <url>`: коди 0/2/1; без прапорця — TOON/JSON/людський через `ToonWriter`/`JsonOutput`. In-process тести через `Dispatcher.Run` з власним екземпляром `GateCommand`: три стани `arv gate`, `--help`, зайві аргументи, `--hook` пропуск (stdout порожній), відмова (рівно один рядок JSON, stderr), невалідний JSON → код 2, виняток усередині → код 2
- [X] T010 [US1] `tests/Arv.Cli.Tests/TestSupport/ArvStdinProcess.cs` (apphost зі stdin-байтами й env, як `ArvProcess`, новий файл) + `tests/Arv.Cli.Tests/GateHookProcessTests.cs`: справжній процес `arv gate --hook` з payload Claude і Copilot (обидві форми), з BOM і CRLF, у репозиторії з апрувом і без; stdout без BOM; `CLAUDE_PROJECT_DIR`/`COPILOT_PROJECT_DIR` з пробілами в шляху

## Phase 4: User Story 3 — `arv init` (P1)

- [X] T011 [P] [US3] `src/Arv.Cli/Init/HookTemplates.cs`, `ClaudeSettingsFile.cs`, `CopilotHooksFile.cs`, `MarkedBlock.cs`, `PrePushHookFile.cs`, `PathProbe.cs`, `InstallResult.cs` + `tests/Arv.Cli.Tests/InitFilesTests.cs` (FR-026…FR-031, R-INIT-1, contracts/hook-files.md — байтово). Злиття `.claude/settings.json` через `JsonNode` (коментарі й кінцеві коми дозволені при читанні) і `Utf8JsonWriter` з відступом 2; чужі ключі/хуки збережені, наш запис замінюється/додається; `\r\n` наявного файлу зберігається; без змін — файл не переписується; невалідний JSON/невірний тип → `ArvException` з текстом із contracts/cli.md. `PrePushHookFile`: тека з `git rev-parse --path-format=absolute --git-path hooks`, маркер, `0755` лише не на Windows, чужий файл → `ArvException`. `PathProbe.IsOnPath("arv")` (Windows — `PATHEXT`). Тести: нові файли, наявні з чужими хуками, повторне злиття, CRLF, невалідний JSON, `core.hooksPath`, linked worktree (спільна тека хуків), чужий `pre-push`
- [X] T012 [US3] `src/Arv.Cli/Commands/InitCommand.cs`, `src/Arv.Cli/Output/InitOutput.cs` + рядок `new InitCommand(),` у `CommandRegistry.cs` (оркестратор) + `tests/Arv.Cli.Tests/InitCommandTests.cs` (залежить від T011). Порядок файлів і вивід — contracts/cli.md; `environment`-шов у конструкторі для `PATH`; тест, що `HOME`/`USERPROFILE`/`XDG_CONFIG_HOME` вказують на порожню тимчасову теку і після `init` вона порожня, а глобальний git config не змінено (SC-005); повторний `init` — усі `unchanged` і байтово ті самі файли; `arv init` з підкаталогу; JSON-формат виводу

## Phase 5: User Story 4 — `pre-push` наскрізно (P2)

- [X] T013 [US4] `tests/Arv.Cli.Tests/PrePushHookTests.cs` (залежить від T009, T012): `arv init --git-hook` у `TempGitRepo` з bare-remote, `PATH` для `git push` = тека apphost + системний `PATH`; push без апруву відхилено з текстом `arv gate:`; з апрувом і закоміченим апрувленим станом — проходить; push з linked worktree; `--no-verify` проходить (задокументоване обмеження). На Windows — `Assert.Inconclusive`

## Phase 6: Критерій готовності і наскрізні перевірки

- [X] T014 [US1] [US2] `tests/Arv.Cli.Tests/GateDoneCriteriaTests.cs` (SC-001 без живих агентів, SC-002, SC-007): apphost `arv init` → `arv submit` → `arv gate --hook` з Claude-payload `git add -A && git commit -m x` → код 2 → апрув через `ReviewService` → код 0 → справжній `git add -A && git commit` → `HEAD^{tree}` без `.arv/` дорівнює апрувленому → зміна файлу → код 2; те саме для Copilot-payload; `TempGitRepo.Snapshot()` до/після кожного виклику gate (крім файлів `init`)
- [X] T015 [P] `tests/Arv.Cli.Tests/GatePerformanceTests.cs` (SC-004; запускається за `ARV_PERF_TEST=1` на опублікованому AOT-бінарнику, як `PerformanceTests`): медіана 20 викликів хука з `ls` ≤ 50 мс і `.arv/` не створено; рішення для commit на 1 000 файлів ≤ 2 с

## Phase 7: Polish

- [X] T016 Повний прогін (включно з `ARV_PERF_TEST=1` для SC-004, цифри — у звіт): `dotnet build` (0 попереджень), `dotnet test -p:ArvSkipWeb=true`, `ARV_PUBLISH_TEST=1` (0 IL-попереджень), AOT `dotnet publish -r osx-arm64` і ручна перевірка `out/arv gate --hook` з payload-файлом
- [X] T017 Оновити [001 extension-points](../001-foundation/contracts/extension-points.md) розділом про `Arv.Core.Gate` (нові типи, без змін наявних) і `quickstart.md` за фактом
- [X] T018 Жива перевірка Claude Code з власником (quickstart §3) у тимчасовому репозиторії поза проєктом
- [X] T019 Жива перевірка Copilot CLI з власником після оновлення (quickstart §4, OQ-9 C)
- [X] T020 Заповнити «Фактичні результати» в `quickstart.md`, закомітити все в гілку worktree (без push і злиття)

## Dependencies & Execution Order

```text
T001 → {T002 → T003, T004, T005, T011}   (хвиля 1: T002+T003 один субагент, T004, T005, T011 — по субагенту)
T003 + T004 → T006 → T008 ; T004 (+T006 reasons) → T007
T005..T008 → T009 → T010
T011 → T012
T009 + T012 → T013, T014 ; T015 після T009
T016 → T017 → T018 → T019 → T020
```
