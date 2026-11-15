# Implementation Plan: Foundation

**Branch**: `001-foundation` | **Date**: 2026-11-15 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/001-foundation/spec.md`

## Summary

Каркас `arv`: рішення з п'яти проєктів за розділом 3 плану, AOT-публікація одного бінарника для
macOS arm64 і Windows x64, власний мінімальний диспетчер команд (`--version`, `--help`, коди
виходу, `--format`, `--debug`), пошук кореня worktree через `git` CLI, лінива `.arv/` з
`.gitignore` і базою SQLite (системна бібліотека, WAL, STRICT-таблиці, міграції через
`user_version` під `BEGIN IMMEDIATE`), вкладання `web/dist` у бінарник через
`ManifestEmbeddedFileProvider`, тести на MSTest і CI на GitHub Actions. Усі технічні рішення
перевірені емпірично — див. [research.md](research.md).

## Technical Context

**Language/Version**: C# latest, .NET 11 (SDK 11.0.100, зафіксовано в `global.json`); TypeScript
для `web/` (Node 24, npm).

**Primary Dependencies**:

| Пакет | Версія | Навіщо | Чому не stdlib | AOT |
|---|---|---|---|---|
| `Microsoft.Data.Sqlite.Core` | 11.0.0 | ADO.NET-доступ до SQLite (розділ 2 плану) | у BCL немає SQLite | ✔ 0 попереджень |
| `SQLitePCLRaw.provider.sqlite3` | 3.0.5 | системна `libsqlite3` на macOS/Linux | потрібен для `.Core` | ✔ |
| `SQLitePCLRaw.provider.winsqlite3` | 3.0.5 | системна `winsqlite3.dll` на Windows | потрібен для `.Core` | ✔ (osx-збірка); Windows — CI |
| `Microsoft.Extensions.FileProviders.Embedded` | 11.0.0 | файлова система поверх вкладених ресурсів, потрібна 003 для `UseStaticFiles` | `GetManifestResourceStream` не дає структури тек | ✔ |
| `MSTest` | 4.5.3 | тести (лише тестові проєкти) | — | не публікується |
| `vite`, `react`, `react-dom`, `typescript`, `@vitejs/plugin-react` | актуальні стабільні, у `package-lock.json` | заглушка `web/` (розділ 2 плану) | — | не стосується |

Розбір аргументів — власний (≈100 рядків), без `System.CommandLine` (принцип VI: обсяг
CLI малий, а залежність додала б розміру і власних конвенцій).

**Storage**: SQLite, `<корінь worktree>/.arv/arv.db`, WAL, STRICT; схема — [data-model.md](data-model.md).

**Testing**: MSTest 4.5.3 на Microsoft.Testing.Platform; інтеграційні тести на справжніх
тимчасових git-репозиторіях; тест публікації вмикається `ARV_PUBLISH_TEST=1`.

**Target Platform**: macOS arm64 (основна), Windows x64 (CI); Linux не блокується.

**Project Type**: CLI-застосунок (один нативний бінарник) + бібліотека + статичний фронт.

**Performance Goals**: `arv --version` < 100 мс; перше відкриття сховища < 1 с (SC-003, SC-004).

**Constraints**: 0 IL2xxx/IL3xxx і 0 MSBuild-попереджень (TWAE); жодних мережевих викликів у
рантаймі; жодних змін поза `.arv/`; мінімальна SQLite 3.37.

**Scale/Scope**: каркас; ~15 C#-файлів продакшн-коду, одна міграція, ~30 тестів.

## Constitution Check

*GATE: перевірено до Phase 0 і повторно після Phase 1.*

| Принцип | Як дотримано | Статус |
|---|---|---|
| I. Local-first | рантайм не робить мережевих викликів; демона в 001 немає; дані лише в `.arv/`. npm і CI — інструменти збірки, не рантайм | ✔ |
| II. AOT без компромісів | `TreatWarningsAsErrors`, `IsAotCompatible` на `Arv.Core`, тест публікації рахує `IL[0-9]{4}`; усі пакети перевірені (research) | ✔ |
| III. Агент — користувач першого класу | стабільні коди виходу 0/1, `--format` розбирається глобально, stderr одним рядком; машинний контракт — [contracts/cli.md](contracts/cli.md) | ✔ |
| IV. Не чіпати роботу користувача | пише лише в `.arv/`; кореневий `.gitignore` не змінюється; тест SC-007 порівнює знімок дерева/індексу/refs | ✔ |
| V. Гейт не залежить від агента | у 001 гейта немає; закладено: сховище працює без демона, з WAL | н/з |
| VI. Мінімум залежностей | кожна залежність обґрунтована в таблиці вище | ✔ |
| VII. Тести на реальному git | `TempGitRepo` на справжньому `git`, без моків; тести на кожен критерій готовності | ✔ |
| Делегування субагентам | дослідження Phase 0 виконали субагенти, ключові твердження перевірено повторно | ✔ |

Порушень немає; розділ Complexity Tracking порожній.

## Project Structure

### Documentation (this feature)

```text
specs/001-foundation/
├── spec.md
├── plan.md                      # цей файл
├── research.md                  # Phase 0
├── data-model.md                # Phase 1
├── quickstart.md                # Phase 1
├── contracts/
│   ├── cli.md                   # публічна поверхня CLI у 001
│   └── extension-points.md      # внутрішній контракт для 002–006
├── checklists/requirements.md
└── tasks.md                     # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
Arv.slnx
global.json                      # SDK 11.0.100, test runner = Microsoft.Testing.Platform
Directory.Build.props            # net11.0, Nullable, TWAE, Version
.github/workflows/ci.yml         # матриця macos-26 / windows-2025
.gitignore                       # bin/, obj/, web/node_modules, web/dist, .arv/

src/Arv.Core/                    # IsAotCompatible
├── ArvException.cs
├── UtcTimestamp.cs
├── Git/
│   ├── Git.cs                   # єдиний запуск git CLI, нормалізація \r\n
│   └── GitResult.cs
├── Repo/
│   ├── RepoInfo.cs
│   └── RepoLocator.cs           # show-toplevel, is-bare-repository
└── Storage/
    ├── ArvStore.cs              # Open: .arv/, .gitignore, мігрування, OpenConnection
    ├── SqliteProvider.cs        # вибір sqlite3/winsqlite3, перевірка версії ≥ 3.37
    ├── Migrator.cs              # user_version, BEGIN IMMEDIATE, ExecuteReader+NextResult
    └── Migrations/
        └── 0001_initial.sql     # EmbeddedResource

src/Arv.Cli/                     # AssemblyName=arv, PublishAot, MSBuild-таргети web
├── Program.cs                   # return Dispatcher.Run(args, CommandRegistry.All, ConsoleIo)
├── Cli/
│   ├── Dispatcher.cs            # глобальні опції, вибір команди, перехоплення помилок
│   ├── GlobalOptions.cs
│   ├── ArgReader.cs
│   ├── CommandContext.cs
│   ├── ICommand.cs
│   ├── OutputFormat.cs
│   ├── HelpPrinter.cs
│   └── VersionInfo.cs
├── Commands/
│   └── CommandRegistry.cs       # список команд; у 001 порожній
└── Web/
    └── EmbeddedWeb.cs

web/                             # Vite + React + TS, заглушка; результат → web/dist
├── package.json, package-lock.json, vite.config.ts, tsconfig.json, index.html
└── src/main.tsx

tests/Arv.Core.Tests/            # MSTest, OutputType=Exe
├── TestSupport/TempGitRepo.cs   # спільний з Cli.Tests через <Compile Include Link>
├── MigratorTests.cs
├── SchemaTests.cs
├── StoreOpenTests.cs
├── ConcurrencyTests.cs
└── RepoLocatorTests.cs

tests/Arv.Cli.Tests/             # MSTest, ProjectReference на Arv.Cli
├── TestSupport/ArvProcess.cs
├── VersionAndHelpTests.cs
├── DispatcherTests.cs           # внутрішньопроцесно, з командами-заглушками
├── EmbeddedWebTests.cs
├── WorkTreeUntouchedTests.cs
└── PublishTests.cs              # ARV_PUBLISH_TEST=1
```

**Structure Decision**: структура з розділу 3 плану без змін. `TempGitRepo` живе в
`tests/Arv.Core.Tests/TestSupport/` і підключається до `Arv.Cli.Tests` як linked-файл, щоб не
створювати шостий проєкт.

## Ключові рішення дизайну

1. **Диспетчер.** `Dispatcher.Run(string[] args, IReadOnlyList<ICommand> commands, ConsoleIo io)`
   розбирає глобальні опції до першого непрефіксованого аргументу, знаходить команду за ім'ям
   (ординально, з урахуванням регістру), створює `CommandContext` і перехоплює винятки.
   Реєстр — явний список в одному файлі, один рядок на команду в алфавітному порядку.
   Відкинуто `[ModuleInitializer]` для самореєстрації: CA2255 при TWAE і неявний порядок.
2. **Формат виводу.** `OutputFormat`: `--format` явно → значення; інакше `Toon`, якщо stdout
   перенаправлено (`Console.IsOutputRedirected`), і `Human`, якщо термінал. Енкодер TOON — 005.
3. **Пошук кореня.** `git rev-parse --is-bare-repository --show-toplevel --git-dir` одним
   викликом з робочої теки; `git` шукається в `PATH` (`git.exe` на Windows). Вихід нормалізується
   (`\r\n` → `\n`, обрізання). Поза репо / bare / немає git → `ArvException` з повідомленням з
   [contracts/cli.md](contracts/cli.md).
4. **Відкриття сховища.** Перевірка `.arv` (тека, не файл) → `Directory.CreateDirectory` →
   `.arv/.gitignore` (створюється, лише якщо відсутній; існуючий не перезаписується) → послідовність
   з R-SQL-2. Перевірка `sqlite_version() ≥ 3.37.0` перед міграціями. Коди 26/11 →
   `ArvException("… is not a valid arv database …")`; файл не чіпається.
5. **Міграції.** Ресурси `Arv.Core.Storage.Migrations.NNNN_*.sql`, відсортовані за номером;
   розрив у нумерації — помилка збірки тесту (`MigratorTests`). Кожна міграція в межах однієї
   `BEGIN IMMEDIATE`-транзакції разом з усіма наступними.
6. **Вкладення web.** Таргети з R-BUILD-3 з нормалізацією `\` → `/` у `Link`.
7. **Версія.** `VersionInfo` читає `AssemblyInformationalVersionAttribute`, обрізає SHA до 7.
8. **Конкурентність у тестах.** У 001 немає команди CLI, що відкриває сховище, а додавати
   приховану діагностичну команду не будемо (публічна поверхня з розділу 4.3 плану). Тому SC-005
   перевіряється в `ConcurrencyTests` десятьма паралельними `ArvStore.Open` з окремими
   з'єднаннями без спільного кешу: SQLite блокує файл однаково для з'єднань одного й різних
   процесів. Багатопроцесну поведінку вже перевірено емпірично (R-SQL-2, 20×30 процесів);
   повторний багатопроцесний тест додає спека 002 на першій команді, що відкриває сховище.

## Ризики

| Ризик | Пом'якшення |
|---|---|
| Поведінка `winsqlite3` і шляхів на Windows не перевірена локально | CI на `windows-2025` з першого пушу; FR-002b; тести використовують `Path.Combine` |
| CI не запускається без GitHub remote | критерій «зелений Windows-прогін» виконується, щойно remote з'явиться; до того — лише macOS |
| Застарілий `web/dist` при `ArvSkipWeb=true` | CI не використовує перемикач; `.gitignore` виключає `web/dist` |
| Зміни в спільних файлах паралельними спеками | `CommandRegistry` — один рядок на команду; міграції — окремі файли з узгодженим номером |

## Complexity Tracking

Порушень конституції немає.
