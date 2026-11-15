---
description: "Task list for 001-foundation"
---

# Tasks: Foundation

**Input**: Design documents from `specs/001-foundation/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: обов'язкові — FR-030..FR-032 і принцип VII конституції. У кожній історії тести
пишуться першими і мають падати до реалізації.

**Organization**: задачі згруповані за user stories зі spec.md. `[P]` — можна віддати окремому
субагенту паралельно (інші файли, немає залежності від незавершених задач); паралельні субагенти
не торкаються спільних файлів (конституція, «Делегування субагентам»).

## Format: `[ID] [P?] [Story] Description`

Шляхи — від кореня репозиторію. Посилання `R-…` — розділи [research.md](research.md).

---

## Phase 1: Setup

**Purpose**: каркас рішення, який збирається порожнім.

- [X] T001 Створити `global.json` (SDK `11.0.100`, `rollForward: latestFeature`, `"test": { "runner": "Microsoft.Testing.Platform" }`), `Directory.Build.props` (`net11.0`, `Nullable`, `ImplicitUsings`, `LangVersion latest`, `TreatWarningsAsErrors`, `AnalysisLevel latest`, `Version 0.1.0`) і доповнити кореневий `.gitignore` записами `bin/`, `obj/`, `web/node_modules/`, `web/dist/`, `.arv/`, `out/`, `TestResults/` (R-BUILD-1)
- [X] T002 Створити проєкти: `src/Arv.Core/Arv.Core.csproj` (classlib, `IsAotCompatible=true`, пакети `Microsoft.Data.Sqlite.Core` 11.0.0, `SQLitePCLRaw.provider.sqlite3` 3.0.5, `SQLitePCLRaw.provider.winsqlite3` 3.0.5), `src/Arv.Cli/Arv.Cli.csproj` (`Microsoft.NET.Sdk`, `OutputType Exe`, `AssemblyName arv`, `RootNamespace Arv.Cli`, `PublishAot`, `InvariantGlobalization`, ProjectReference на Arv.Core, пакет `Microsoft.Extensions.FileProviders.Embedded` 11.0.0), мінімальний `src/Arv.Cli/Program.cs`, що повертає 0; `Arv.slnx` з обома проєктами (`dotnet sln add --include-references false`, R-BUILD-1; FR-001)
- [X] T003 [P] Створити тестові проєкти `tests/Arv.Core.Tests/Arv.Core.Tests.csproj` і `tests/Arv.Cli.Tests/Arv.Cli.Tests.csproj` (MSTest 4.5.3, `OutputType Exe`, `EnableMSTestRunner true`, `IsPackable false`; ProjectReference на Arv.Core і, для Cli.Tests, на Arv.Cli) і додати їх у `Arv.slnx` (R-BUILD-5). Залежить від T002
- [X] T004 [P] Створити заглушку `web/` на Vite + React + TypeScript через npm: `web/package.json` (скрипт `build` → `tsc -b && vite build`), `web/package-lock.json`, `web/vite.config.ts` (`outDir: 'dist'`, `base: './'`), `web/tsconfig.json`, `web/index.html`, `web/src/main.tsx` з текстом «arv» (R-BUILD-3). Перевірити `npm ci && npm run build` → `web/dist/index.html`
- [X] T005 Перевірити: `dotnet build Arv.slnx` і `dotnet test` проходять з 0 попереджень (тестів ще немає)

**Checkpoint**: рішення збирається, тестовий раннер запускається.

---

## Phase 2: Foundational

**Purpose**: спільні типи й тестова інфраструктура, потрібні всім історіям.

- [X] T006 [P] Створити `src/Arv.Core/ArvException.cs` (виняток з повідомленням для користувача) і `src/Arv.Core/UtcTimestamp.cs` (`Now()` і `Format(DateTimeOffset)` → `yyyy-MM-ddTHH:mm:ss.fffZ` в UTC, invariant culture; FR-018a)
- [X] T007 [P] Створити `src/Arv.Core/Git/Git.cs` і `src/Arv.Core/Git/GitResult.cs`: пошук `git`/`git.exe` у `PATH`, запуск через `Process` з `ArgumentList`, без shell, з `LC_ALL=C`, захоплення stdout/stderr/коду, нормалізація `\r\n` → `\n`; відсутній git → `ArvException("git executable not found in PATH.")` (contracts/extension-points.md §3, FR-002b)
- [X] T008 [P] Створити `tests/Arv.Core.Tests/TestSupport/TempGitRepo.cs`: тимчасова тека, `git init` з локальними `user.name`/`user.email` і `init.defaultBranch=main`, опційний перший коміт, `Snapshot()` (вивід `git status --porcelain=v2 --untracked-files=all --ignored`, `git ls-files -s`, `git for-each-ref`, хеші файлів поза `.arv/`), видалення в `Dispose`; підключити до `tests/Arv.Cli.Tests/Arv.Cli.Tests.csproj` як linked-файл (`<Compile Include=... Link=...>`) (FR-031)
- [X] T009 [P] Створити `tests/Arv.Core.Tests/GitTests.cs`: запуск `git --version`, нормалізація кінців рядків, помилка при порожньому `PATH`

**Checkpoint**: спільна інфраструктура готова — історії можна вести паралельно.

---

## Phase 3: User Story 1 — Один самодостатній бінарник `arv` (P1) 🎯 MVP

**Goal**: `arv --version`, `arv --help`, коди виходу, AOT-публікація без попереджень.

**Independent Test**: quickstart §2–§4 — publish з 0 `IL[0-9]{4}`, `--version` з порожньої теки,
`foo` → код 1.

### Tests (спершу, мають падати)

- [X] T010 [P] [US1] Створити `tests/Arv.Cli.Tests/TestSupport/ArvProcess.cs` (запуск apphost `arv`/`arv.exe` з `AppContext.BaseDirectory`, повертає код, stdout, stderr; таймаут) і `tests/Arv.Cli.Tests/TestSupport/RepoRootFinder.cs` (підйом до `Arv.slnx`) (R-BUILD-6; FR-031)
- [X] T011 [P] [US1] Створити `tests/Arv.Cli.Tests/VersionAndHelpTests.cs`: `--version` → один рядок за регулярним виразом `^arv \d+\.\d+\.\d+(\+[0-9a-f]{7})?\n$`, код 0, працює в теці поза git; `--help`, `-h` і без аргументів → `Usage:` і `Commands:`, код 0 (FR-005, FR-006, FR-014, contracts/cli.md)
- [X] T012 [P] [US1] Створити `tests/Arv.Cli.Tests/DispatcherTests.cs` (внутрішньопроцесно через `Dispatcher.Run` з записом у `StringWriter`): невідома команда → stderr `arv: unknown command 'foo'. Run 'arv --help'.` і 1; невідома глобальна опція → 1; `--format xml` → 1; `--format json`/`toon` розбираються; команда-заглушка з `ArvException` → `arv: <msg>` і 1; з довільним винятком → 1 без стеку, зі стеком при `--debug` і при `ARV_DEBUG=1` (FR-007, FR-008, FR-009, FR-011)
- [X] T013 [P] [US1] Створити `tests/Arv.Cli.Tests/PublishTests.cs`, активний лише при `ARV_PUBLISH_TEST=1` (інакше `Assert.Inconclusive`): `dotnet publish src/Arv.Cli -c Release -r <поточний RID> -o <tmp>`, код 0, 0 збігів `IL[0-9]{4}`, у теці один виконуваний файл (ігнорувати `*.dSYM`, `*.pdb`), копія в порожню теку відповідає на `--version` кодом 0; час — медіана 5 запусків після одного прогріву, поріг 100 мс локально і м'який поріг 500 мс, якщо задано `CI` (фактичне значення друкується в лог тесту) (FR-002, FR-003, FR-032, SC-001, SC-002, SC-003)

### Implementation

- [X] T014 [P] [US1] Створити `src/Arv.Cli/Cli/OutputFormat.cs` (`Human`, `Toon`, `Json`), `src/Arv.Cli/Cli/GlobalOptions.cs` (розбір `--version`, `--help`/`-h`, `--format <v>`, `--debug` до імені команди; визначення типового формату за `Console.IsOutputRedirected`) і `src/Arv.Cli/Cli/ArgReader.cs` (допоміжний розбір аргументів команди: прапорці, опції зі значенням, позиційні; помилки → `ArvException`) (plan, рішення 1–2)
- [X] T015 [P] [US1] Створити `src/Arv.Cli/Cli/VersionInfo.cs`: читання `AssemblyInformationalVersionAttribute`, обрізання SHA після `+` до 7 символів (R-BUILD-4)
- [X] T016 [US1] Створити `src/Arv.Cli/Cli/ICommand.cs`, `src/Arv.Cli/Cli/CommandContext.cs` (поки без `Repo`/`Store`: `Args`, `Format`, `StdoutIsTerminal`, `Out`, `Err`, `WorkingDirectory`), `src/Arv.Cli/Cli/ConsoleIo.cs` (stdout/stderr/робоча тека/змінні середовища як абстракція для тестів), `src/Arv.Cli/Cli/HelpPrinter.cs` (формат з contracts/cli.md, `(none yet)` для порожнього реєстру, команди за алфавітом) і `src/Arv.Cli/Commands/CommandRegistry.cs` (порожній `IReadOnlyList<ICommand> All`) (contracts/extension-points.md §1–§2)
- [X] T017 [US1] Створити `src/Arv.Cli/Cli/Dispatcher.cs` (`Run(string[] args, IReadOnlyList<ICommand> commands, ConsoleIo io)`: глобальні опції → `--version`/`--help` → пошук команди → `CommandContext` → `Run`; перехоплення `ArvException` і інших винятків з повідомленнями з contracts/cli.md) і оновити `src/Arv.Cli/Program.cs`. Залежить від T014–T016
- [X] T018 [US1] Прогнати T011–T013 (`ARV_PUBLISH_TEST=1 dotnet test tests/Arv.Cli.Tests`; таргетів web у цій фазі ще немає, тож publish іде без них) і quickstart §2–§4; усунути попередження

**Checkpoint**: критерії готовності 1 і 2 виконані на macOS.

---

## Phase 4: User Story 2 — Службова тека і порожня база (P1)

**Goal**: `ArvStore.Open` знаходить корінь worktree, створює `.arv/`, `.gitignore`, базу з
схемою з data-model.md, мігрує безпечно і атомарно.

**Independent Test**: quickstart §5 — `dotnet test tests/Arv.Core.Tests`.

### Tests (спершу, мають падати)

- [X] T019 [P] [US2] Створити `tests/Arv.Core.Tests/RepoLocatorTests.cs`: корінь з підтеки `a/b`, з теки `.git/` і з `.arv/`, через symlink на теку репо (на Windows — `Assert.Inconclusive`), у репозиторії без комітів, у додатковому worktree (`git worktree add`) — корінь worktree; поза репо, у bare-репозиторії → `ArvException` з текстами з contracts/cli.md (FR-012, FR-013)
- [X] T020 [P] [US2] Створити `tests/Arv.Core.Tests/SchemaTests.cs`: після `Open` — `user_version = 1`, `journal_mode = wal`, таблиці `review`, `round`, `thread`, `comment` — STRICT, з колонками з data-model.md; негативні вставки: недопустимий `status`/`kind`/`verdict`/`side`/`type`/`author`, `is_lesson = 2`, `line_end < line_start`, `number = 0`, невалідний `created_at`, порушення FK, thread з `round_id` іншого рев'ю, друге `open` рев'ю на ту саму гілку (і дозволене `closed`) (FR-017, FR-018, FR-018a, FR-019)
- [X] T021 [P] [US2] Створити `tests/Arv.Core.Tests/MigratorTests.cs`: з нуля до останньої версії; з проміжної версії застосовуються лише відсутні міграції, дані зберігаються (тестовий набір міграцій 1..3 через ін'єкцію в `Migrator`); `user_version` новіша за відому → `ArvException`, SHA файлу бази без змін; збій посеред міграції, де перед помилковою інструкцією стоїть `SELECT` — версія і схема без змін (R-SQL-3); вбудовані міграції пронумеровані без пропусків, починаючи з 1 (FR-020, FR-021, FR-022)
- [X] T022 [P] [US2] Створити `tests/Arv.Core.Tests/StoreOpenTests.cs`: з підтеки створюються лише `<root>/.arv/arv.db` і `<root>/.arv/.gitignore` (вміст `arv.db`, `arv.db-wal`, `arv.db-shm`), у підтеці нічого; повторне `Open` не змінює схему; наявний `.arv/.gitignore` не перезаписується; `.arv` як файл → `ArvException`; текстовий файл замість `arv.db` → `ArvException`, SHA і mtime без змін; кореневий `.gitignore` не змінюється; `TempGitRepo.Snapshot()` поза `.arv/` до і після однаковий; перше `Open` у свіжому репо триває < 1 с (`Stopwatch`, фактичне значення в лог) (FR-015, FR-016, FR-024, FR-025, SC-004, SC-007)
- [X] T023 [P] [US2] Створити `tests/Arv.Core.Tests/ConcurrencyTests.cs`: 10 паралельних `ArvStore.Open` на свіжому репозиторії (окремі з'єднання, `Task.WhenAll` зі стартовим бар'єром) — без винятків, `user_version = 1`, кожна таблиця існує рівно один раз; повторити 5 разів (FR-023, SC-005)

### Implementation

- [X] T024 [P] [US2] Створити `src/Arv.Core/Repo/RepoInfo.cs` і `src/Arv.Core/Repo/RepoLocator.cs`: один виклик `git rev-parse --is-bare-repository --show-toplevel --git-dir` з робочої теки; розбір виводу; bare / не репо → `ArvException`; нативні абсолютні шляхи (plan, рішення 3)
- [X] T025 [P] [US2] Створити `src/Arv.Core/Storage/Migrations/0001_initial.sql` строго за data-model.md (STRICT-таблиці, CHECK, частковий унікальний індекс, складений FK, індекси) і позначити `Migrations/*.sql` як `EmbeddedResource` в `src/Arv.Core/Arv.Core.csproj`
- [X] T026 [P] [US2] Створити `src/Arv.Core/Storage/SqliteProvider.cs`: потокобезпечна одноразова ініціалізація — `winsqlite3` на Windows, інакше `sqlite3`; `EnsureMinimumVersion(conn)` → `ArvException`, якщо `sqlite_version() < 3.37.0` (R-SQL-1; FR-002a)
- [X] T027 [US2] Створити `src/Arv.Core/Storage/Migration.cs` і `src/Arv.Core/Storage/Migrator.cs`: завантаження вбудованих скриптів за номером з імені; конструктор з довільним списком міграцій для тестів; послідовність з R-SQL-2 (`busy_timeout` → читання версії → перевірка «новіша» → `journal_mode=WAL` з повтором на BUSY/LOCKED → `foreign_keys` → `BEGIN IMMEDIATE` → повторне читання → застосування → `PRAGMA user_version` → `COMMIT`); виконання скриптів лише через `ExecuteReader` + `NextResult` (R-SQL-3). Залежить від T025, T026
- [X] T028 [US2] Створити `src/Arv.Core/Storage/ArvStore.cs`: `Open(RepoInfo)` — перевірка `.arv` (тека, не файл), створення теки й `.gitignore` (лише якщо відсутній), відкриття через `Migrator`, класифікація кодів 26/11 у `ArvException` без змін файлу; `OpenConnection()` з `foreign_keys = ON` і `busy_timeout = 10000`; `DatabasePath`, `SchemaVersion` (plan, рішення 4). Залежить від T024, T027
- [X] T029 [US2] Прогнати `dotnet test tests/Arv.Core.Tests` і `dotnet build src/Arv.Core -c Release` (0 попереджень; AOT-аналізатори активні завдяки `IsAotCompatible`)

**Checkpoint**: критерій готовності 3 виконаний; US1 і US2 працюють незалежно.

---

## Phase 5: User Story 3 — Розширюваний каркас (P2)

**Goal**: команда отримує ліниві `Repo` і `Store`; нова команда додається новим файлом і одним
рядком; нова міграція — новим файлом.

**Independent Test**: внутрішньопроцесні тести з командою-заглушкою; тест з додатковою міграцією.

### Tests (спершу, мають падати)

- [X] T030 [P] [US3] Розширити `tests/Arv.Cli.Tests/DispatcherTests.cs` тестами з командами-заглушками: заглушка з'являється в `--help` з описом; отримує `Args` після імені; заглушка, що звертається до `ctx.Store`, з підтеки тимчасового репо створює `.arv/arv.db` у корені і повертає 0; поза репо → `arv: not inside a git work tree.` і 1, `.arv/` не створено; заглушка, що не звертається до `Repo`/`Store`, не викликає git і не створює `.arv/` (FR-010, FR-013, SC-006)
- [X] T031 [P] [US3] Створити `tests/Arv.Cli.Tests/WorkTreeUntouchedTests.cs`: у `TempGitRepo` з комітом, незакоміченими змінами, staged-змінами і новим файлом запуск заглушки зі `Store` не змінює `Snapshot()` поза `.arv/` (FR-025, SC-007)

### Implementation

- [X] T032 [US3] Додати в `src/Arv.Cli/Cli/CommandContext.cs` ліниві властивості `Repo` (через `RepoLocator.Locate(WorkingDirectory, git)`) і `Store` (через `ArvStore.Open(Repo)`, закривається диспетчером після `Run`) (contracts/extension-points.md §2)
- [X] T033 [US3] Задокументувати в XML-коментарях `src/Arv.Cli/Commands/CommandRegistry.cs` і `src/Arv.Core/Storage/Migrator.cs` правила додавання команди (новий файл + один рядок за алфавітом) і міграції (новий `NNNN_*.sql`, номер узгоджується з адвайзором)
- [X] T034 [US3] Прогнати `dotnet test -p:ArvSkipWeb=true`

**Checkpoint**: каркас готовий для паралельних спек 003/005/006.

---

## Phase 6: User Story 4 — Вкладена вебчастина (P2)

**Goal**: publish збирає `web/` і вкладає `web/dist/**` у бінарник; `EmbeddedWeb` читає файли.

**Independent Test**: `EmbeddedWebTests` + publish без `ArvSkipWeb` у порожню теку.

### Tests (спершу, мають падати)

- [X] T035 [P] [US4] Створити `tests/Arv.Cli.Tests/EmbeddedWebTests.cs`: якщо `web/dist/index.html` існує — `EmbeddedWeb.IsAvailable`, `TryRead("index.html")` побайтово дорівнює файлу, перелік містить усі файли `web/dist/**` з `/`-шляхами (зокрема з `assets/`); `TryRead("nope.txt")` → `false` без винятку; якщо web не зібрано (`ArvSkipWeb`) — `Assert.Inconclusive` (FR-026..FR-028)
- [X] T036 [P] [US4] Розширити `tests/Arv.Cli.Tests/PublishTests.cs`: publish без `ArvSkipWeb` автоматично створює `web/dist/index.html`; publish з `-p:ArvSkipWeb=true` завершується кодом ≠ 0; у теці публікації немає `wwwroot/` і `*.staticwebassets.*`; оновити передумови T013: з цієї фази publish потребує Node/npm у `PATH` — якщо їх немає, `Assert.Inconclusive` з поясненням (FR-027, FR-029)

### Implementation

- [X] T037 [US4] Додати в `src/Arv.Cli/Arv.Cli.csproj` властивості `ArvWebDir`, `ArvWebDist`, `ArvSkipWeb` і таргети `ArvNpmCi`, `ArvBuildWeb`, `ArvEmbedWeb` з R-BUILD-3, з нормалізацією `\` → `/` у `Link` (`webroot/…`), умовним `GenerateEmbeddedFilesManifest` і `<Error>` для publish з `ArvSkipWeb=true` або без `web/dist/index.html`
- [X] T038 [US4] Створити `src/Arv.Cli/Web/EmbeddedWeb.cs`: `IsAvailable` (є ресурс `Microsoft.Extensions.FileProviders.Embedded.Manifest.xml`), `Files` (`ManifestEmbeddedFileProvider(assembly, "webroot")` або `NullFileProvider`), `TryRead`, `List()` (contracts/extension-points.md §5). Залежить від T037
- [X] T039 [US4] Перевірити інкрементальність: друга `dotnet build src/Arv.Cli` не запускає npm; зламаний `web/src/main.tsx` → publish код 1 без бінарника (відновити після перевірки); прогнати `ARV_PUBLISH_TEST=1 dotnet test`

**Checkpoint**: усі чотири історії працюють.

---

## Phase 7: Polish & Cross-Cutting

- [X] T040 [P] Створити `.github/workflows/ci.yml`: тригери `push` і `pull_request`; матриця `macos-26`/`osx-arm64`/`arv` і `windows-2025`/`win-x64`/`arv.exe`, `fail-fast: false`; `actions/checkout@v7`, `actions/setup-dotnet@v6` (`11.0.x`), `actions/setup-node@v7` (24); кроки: publish у `out` з `tee`, перевірка `! grep -E 'IL[0-9]{4}'`, `./out/<exe> --version`, `ARV_PUBLISH_TEST=1 dotnet test -c Release`; без публікації артефактів (R-CI, FR-033)
- [X] T041 [P] Переглянути весь код на FR-002b: `Path.Combine`/`Path.DirectorySeparatorChar`, жодних жорстко заданих `/` у файлових шляхах ОС, `git.exe`, `\r\n` у виводі git, `StringComparison.Ordinal`, invariant culture у форматуванні. Також FR-004: у `src/` немає `HttpClient`, `WebRequest`, `Socket`, `Dns` чи інших мережевих API (перевірка grep, результат у звіті)
- [X] T042 Пройти [quickstart.md](quickstart.md) §1–§7 вручну на macOS; зафіксувати фактичний час `--version` і розмір бінарника в `specs/001-foundation/quickstart.md` (розділ «Фактичні результати»)
- [X] T043 Звірити реалізацію з критерієм готовності 001 у `docs/plan.md` і з усіма FR/SC spec.md; невиконане (зокрема зелений Windows-прогін CI до появи remote) явно зазначити у звіті власнику; SC-002 («без рантайму .NET») зазначити як наслідок AOT і перевірки «один файл у порожній теці», бо CI-раннери мають .NET

---

## Dependencies & Execution Order

```text
Phase 1 Setup ──► Phase 2 Foundational ──┬─► US1 (Phase 3) ──┐
                                         ├─► US2 (Phase 4) ──┼─► US3 (Phase 5) ──┐
                                         └─► US4 (Phase 6)* ─┘                   ├─► Polish (Phase 7)
                                                                                 ┘
```

- **US1** і **US2** незалежні одна від одної після Phase 2 (різні проєкти й файли).
- **US3** залежить від US1 (`CommandContext`, `Dispatcher`) і US2 (`RepoLocator`, `ArvStore`).
- **US4** залежить лише від Phase 1 (T004) і Phase 2; *T036 розширює `PublishTests.cs` з US1, а
  T037 змінює `Arv.Cli.csproj` — виконувати після T013 і T018, щоб не конфліктувати з US1.
- Усередині історії: тести → типи → сервіси → інтеграція → прогін.

## Parallel Opportunities (для субагентів)

- Phase 1: T003 і T004 паралельно після T002.
- Phase 2: T006, T007, T008, T009 — чотири незалежні файли.
- US1 тести: T010–T013 паралельно; реалізація: T014 і T015 паралельно.
- US2 тести: T019–T023 паралельно (п'ять файлів); реалізація: T024, T025, T026 паралельно.
- US1 і US2 можна вести двома субагентами одночасно: US1 торкається лише `src/Arv.Cli` і
  `tests/Arv.Cli.Tests`, US2 — лише `src/Arv.Core` і `tests/Arv.Core.Tests`.
- Polish: T040 і T041 паралельно.

### Приклад: US2 одним пакетом доручень

```text
Субагент A: T019 RepoLocatorTests.cs     Субагент D: T022 StoreOpenTests.cs
Субагент B: T020 SchemaTests.cs          Субагент E: T023 ConcurrencyTests.cs
Субагент C: T021 MigratorTests.cs
──► потім: T024 | T025 | T026 паралельно ──► T027 ──► T028 ──► T029 (оркестратор)
```

## Implementation Strategy

1. **MVP = Phase 1 + Phase 2 + US1**: бінарник з `--version` і чистою AOT-публікацією —
   критерії готовності 1–2.
2. **+ US2**: порожня база — критерій 3; на цьому 001 формально виконує «готово, коли».
3. **+ US3, US4**: розширюваність і вкладений web — потрібні 002–004; без них 001 не
   закривається, бо входять у «що входить» з розділу 5 плану.
4. **Polish**: CI і кросплатформна ревізія; перевірка оркестратором diff і результатів тестів
   після кожної фази (звіт субагента не є доказом).
