# Research: Foundation (001)

Усі висновки перевірені емпірично на macOS arm64 (SDK 11.0.100, Xcode 27.2) у тимчасових
проєктах поза репозиторієм. Windows перевіряється CI (FR-033). Дослідження виконували субагенти;
ключові твердження оркестратор перевірив повторно (позначено ✔).

## R-ENV. Оточення

- **Decision**: .NET 11 GA — SDK 11.0.100, рантайми Microsoft.NETCore.App і
  Microsoft.AspNetCore.App 11.0.0. Native AOT на macOS бере clang/ld з Xcode, додаткових
  workloads не треба.
- **Rationale**: закриває відкрите питання 001 плану.
- **Gotcha**: `dsymutil` під час лінкування друкує рядки зі словом «warning» (debug map, module
  cache). Це не попередження MSBuild; «нуль попереджень» перевіряється за IL2xxx/IL3xxx і
  підсумком MSBuild.

## R-SQL-1. Нативна SQLite: системна бібліотека ✔

- **Decision**: `Microsoft.Data.Sqlite.Core` 11.0.0 + `SQLitePCLRaw.provider.sqlite3` 3.0.5 +
  `SQLitePCLRaw.provider.winsqlite3` 3.0.5. На старті процесу, один раз:
  `OperatingSystem.IsWindows() ? new SQLite3Provider_winsqlite3() : new SQLite3Provider_sqlite3()`
  → `SQLitePCL.raw.SetProvider(...)`.
- **Rationale**: рішення власника (розділ 2 плану). AOT-публікація osx-arm64 дає один файл,
  0 IL-попереджень, WAL працює ✔.
- **Alternatives**: `Microsoft.Data.Sqlite` (bundle_e_sqlite3) — потребує `libe_sqlite3.dylib`
  поруч, порушує «один бінарник»; статичне лінкування — власна збірка нативної бібліотеки під
  кожну платформу, невиправдана складність.
- **Gotcha**: версія SQLite залежить від ОС. macOS: 3.54. Windows (`winsqlite3.dll`): офіційної
  таблиці версій немає, за повідомленнями Server 2022 — 3.43+, після оновлень 2026 — 3.50+.
  Тому при відкритті перевіряється `sqlite_version() >= 3.37.0` (мінімум для STRICT) з
  зрозумілою помилкою.

## R-SQL-2. Міграції і конкурентне створення

- **Decision**: версія в `PRAGMA user_version`; міграції — пронумеровані SQL-ресурси в
  `Arv.Core`. Послідовність відкриття:
  1. `busy_timeout = 10000`.
  2. Прочитати `user_version` (без запису); якщо вона більша за останню відому — помилка.
  3. `journal_mode = WAL` (з повтором на SQLITE_BUSY/LOCKED).
  4. `foreign_keys = ON`.
  5. Якщо версія актуальна — готово, без транзакції.
  6. `BEGIN IMMEDIATE`, повторно прочитати `user_version`, застосувати відсутні міграції,
     після кожної `PRAGMA user_version = N`, `COMMIT`.
- **Rationale**: 5×10 і 20×30 одночасних процесів на свіжому файлі — усі з кодом 0, схема
  створена рівно один раз. `BEGIN IMMEDIATE` серіалізує мігрантів; повторне читання версії
  всередині транзакції прибирає гонку. `user_version` транзакційний.
- **Alternatives**: таблиця `schema_migrations` — зайва для лінійних міграцій; file lock поза
  SQLite — дублює те, що SQLite вже вміє.

## R-SQL-3. Виконання багатоінструкційних скриптів ✔

- **Decision**: міграційний скрипт виконується через `ExecuteReader()` з
  `while (reader.NextResult()) {}`, ніколи через `ExecuteNonQuery()`.
- **Rationale**: `ExecuteNonQuery` для скрипта, де перед помилковою інструкцією є інструкція з
  результатом, **мовчки зупиняється без винятку** — решта скрипта не виконується, а транзакція
  комітиться ✔ (відтворено: `CREATE a; SELECT 1; INSERT INTO nope…; CREATE b` → без помилки,
  створено лише `a`). Результат дають не лише SELECT/PRAGMA, а й, наприклад, `ALTER TABLE … ADD
  COLUMN` на STRICT-таблиці. `ExecuteReader` + `NextResult` коректно кидає помилку ✔.
- **Test**: обов'язковий тест на збій посеред міграції з інструкцією-з-результатом перед
  помилкою (FR-030).

## R-SQL-4. Можливості схеми

- **Decision**: таблиці `STRICT`; переліки через `CHECK`; частковий унікальний індекс для
  відкритого рев'ю; зовнішні ключі з `PRAGMA foreign_keys = ON` на кожному з'єднанні.
- **Rationale**: на 3.54 усе працює: CHECK відхиляє (19/275), частковий індекс — друге `open`
  відхиляє (2067), `closed` пропускає; FK (787); STRICT відхиляє текст у INTEGER (3091);
  `RETURNING` працює. STRICT потребує 3.37+, що покривається перевіркою з R-SQL-1.

## R-SQL-5. Пошкоджена база і новіша схема

- **Decision**: відкриття не пише нічого до перевірки версії; помилки SQLite класифікуються:
  26 `SQLITE_NOTADB` і 11 `SQLITE_CORRUPT` → «не є коректною базою arv».
- **Rationale**: текстовий файл дає 26 на першому запиті, SHA і mtime не змінюються, супутні
  файли не з'являються. Новіша схема (`user_version = 99`) — файл бази не змінюється
  (для WAL-бази можуть з'явитися `-wal`/`-shm`, це допустимо). Порожній файл SQLite вважає новою
  базою з версією 0 — це прийнятна поведінка.

## R-CI. GitHub Actions

- **Decision**: матриця `macos-26` (arm64, `osx-arm64`) і `windows-2025` (x64, `win-x64`), явні
  версії образів замість `-latest`. Дії: `actions/checkout@v7`, `actions/setup-dotnet@v6`
  (`11.0.x`), `actions/setup-node@v7` (Node 24). Кроки: publish → перевірка відсутності
  `IL[0-9]{4}` у виводі → `arv --version` → `dotnet test`.
- **Rationale**: на `windows-2025` є VS 2022 17.14 з NativeDesktop/VC tools — AOT-публікація
  працює без додаткового налаштування.
- **Gotcha**: CI не публікує артефакти назовні (FR-033). Запуск потребує GitHub remote, якого
  поки немає.

## R-BUILD-1. Структура рішення ✔

- **Decision**: `Arv.slnx` (формат, який SDK 11 створює типово), `Directory.Build.props` зі
  спільним: `net11.0`, `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors=true`,
  `AnalysisLevel=latest`, `Version=0.1.0`. `global.json` фіксує SDK `11.0.100`
  (`rollForward: latestFeature`). `Arv.Core` має `IsAotCompatible=true`: AOT/trim-аналізатори
  спрацьовують уже на звичайному `dotnet build` (IL2026/IL3050 падають помилками).
- **Gotcha**: `dotnet sln add` з типовим `--include-references true` пише «added», але мовчки
  не додає проєкт у slnx — використовувати `--include-references false`.

## R-BUILD-2. SDK для Arv.Cli ✔

- **Decision**: `Microsoft.NET.Sdk` (не Web). Спека 003 додасть
  `<FrameworkReference Include="Microsoft.AspNetCore.App" />`.
- **Rationale**: перевірено, що `CreateSlimBuilder` + статика з `ManifestEmbeddedFileProvider` +
  source-gen JSON на звичайному SDK дають 0 попереджень і один файл, а publish не тягне
  `wwwroot/` і `*.staticwebassets.*.json` (проблема Web SDK).
- **Gotcha**: для ASP.NET Core на звичайному SDK потрібні явні `using Microsoft.AspNetCore.Builder;`
  і `using Microsoft.Extensions.DependencyInjection;`.

## R-BUILD-3. Вкладання web/ ✔

- **Decision**: npm (lockfile комітиться). Три MSBuild-таргети в `Arv.Cli.csproj`:
  `ArvNpmCi` (Inputs: `package-lock.json`), `ArvBuildWeb` (Inputs: джерела web/, Outputs:
  `web/dist/index.html`) і `ArvEmbedWeb` (`BeforeTargets=BeforeBuild`, виконується завжди):
  вкладає `web/dist/**` як `EmbeddedResource` з `Link="webroot/…"` і вмикає
  `GenerateEmbeddedFilesManifest` лише якщо файли є. Рантайм:
  `new ManifestEmbeddedFileProvider(assembly, "webroot")`. Перемикач `-p:ArvSkipWeb=true`
  пропускає npm; publish з ним або без `web/dist/index.html` падає з `<Error>`.
- **Rationale**: інкрементально (повторна збірка не запускає npm); зламаний TS → publish код 1
  без бінарника.
- **Alternatives**: pnpm — потребує corepack, зайва залежність; `GetManifestResourceStream`
  напряму — без структури тек і переліку файлів.
- **Gotchas**:
  - `Link` MUST містити лише `/`; `%(RecursiveDir)` на Windows дає `\` → нормалізувати через
    `$([System.String]::Copy('%(RecursiveDir)').Replace('\','/'))`. Перевіряє CI на Windows.
  - Маніфест без жодного файлу дає попередження (= помилка при TWAE) — тому умовне ввімкнення;
    у рантаймі відсутність UI визначається відсутністю ресурсу маніфесту.
  - `_IsPublishing` ставить лише `dotnet publish`.
  - `ArvSkipWeb=true` вкладе старий `web/dist`, якщо він лишився локально; CI запускає тести без
    перемикача (Node є), тож не залежить від локального стану.

## R-BUILD-4. Версія ✔

- **Decision**: SDK сам додає `+<повний SHA>` до `AssemblyInformationalVersion` у git-репозиторії
  (вбудований SourceLink); без комітів суфікса немає. Читання без рефлексії-попереджень:
  `typeof(X).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()`. `arv --version`
  обрізає SHA до 7 символів: `arv 0.1.0+649bf32`.

## R-BUILD-5. Тестовий фреймворк

- **Decision**: MSTest 4.5.3 на Microsoft.Testing.Platform для обох тестових проєктів
  (`OutputType=Exe`, `EnableMSTestRunner=true`), у `global.json`
  `"test": { "runner": "Microsoft.Testing.Platform" }`.
- **Rationale**: від Microsoft, без сторонніх залежностей (принцип VI), аналізатори MSTest при TWAE
  ловлять помилки в тестах. xUnit v3 (`xunit.v3.mtp-v2` 4.0.3) теж працює — відкинуто як
  сторонній.
- **Gotchas**: без налаштування в `global.json` `dotnet test` падає з «VSTest target is no longer
  supported»; шаблон SDK ставить застарілий MSTest 4.2.3 — фіксуємо версію явно.

## R-BUILD-6. Як тести запускають arv ✔

- **Decision**:
  - `Arv.Cli.Tests` має `ProjectReference` на `Arv.Cli`; у bin тестів опиняється apphost
    `arv`/`arv.exe`, який тести запускають через `Process` (швидко, без AOT).
  - Внутрішньопроцесні тести диспетчера викликають `Dispatcher.Run(args, registry, io)` з
    тестовими командами-заглушками — так перевіряються US3 і помилки «потрібне сховище» без
    розширення публічного переліку команд.
  - Тест публікації вмикається змінною `ARV_PUBLISH_TEST=1`: виконує `dotnet publish` у тимчасову
    теку, перевіряє 0 `IL[0-9]{4}`, один файл (крім `.dSYM`/`.pdb`), запуск `--version` з порожньої
    теки. Без змінної — `Assert.Inconclusive`. CI її вмикає.
  - Корінь репозиторію в тестах знаходиться підйомом до `Arv.slnx` (не відносні шляхи від bin).
