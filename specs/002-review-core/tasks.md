---
description: "Task list for 002-review-core"
---

# Tasks: Review Core

**Input**: Design documents from `specs/002-review-core/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: обов'язкові: принцип VII конституції і критерії SC-001…SC-009. У кожній задачі тести
пишуться разом з кодом або першими. Моків git немає, лише `TempGitRepo`.

**Organization**: задачі згруповані за user stories зі spec.md. `[P]` означає, що задачу можна
віддати окремому субагенту паралельно: файли інші, від незавершених задач вона не залежить.
Паралельні субагенти не торкаються спільних файлів. Рішення контрольної точки 2 (OQ-5, OQ-6, OQ-7 = A) уже враховано в задачах.

**Платформа (кожному субагенту)**: перевірка лише на macOS, а код MUST враховувати Windows:
- шляхи ОС лише через `Path.Combine` / `Path.GetTempPath`, без жорстко заданого `/`;
- `git.exe` (уже в `Git`);
- `\r\n` у виводі git;
- ординальні порівняння (`StringComparison.Ordinal`) і `CultureInfo.InvariantCulture`;
- шляхи в репозиторії (diff, треди, ref-и) завжди з `/`.

Windows-специфічні тести роблять `Assert.Inconclusive` на інших ОС. Не стверджувати, що Windows
працює.

## Format: `[ID] [P?] [Story] Description`

Шляхи — від кореня репозиторію. `R-…` посилаються на розділи [research.md](research.md), `FR-`/`SC-` — на [spec.md](spec.md).

---

## Phase 1: Setup

**Purpose**: базова точка й тестова інфраструктура.

- [x] T001 Перевірити базову точку: `dotnet build Arv.slnx -p:ArvSkipWeb=true` і `dotnet test -p:ArvSkipWeb=true` на гілці `002-review-core` дають 0 попереджень і 136 зелених тестів; зафіксувати кількість у звіті
- [x] T002 Додати в `tests/Arv.Core.Tests/TestSupport/TempGitRepo.cs`:
  - параметр `Snapshot(bool excludeArvRefs = false)`, який при `true` виключає рядки `refs/arv/` з секції `# refs` (SC-004);
  - допоміжні `Commit(string message)` і `SwitchNewBranch(string name)` (через `RunGit`).

  Наявні виклики `Snapshot()` не змінюються.

---

## Phase 2: Foundational (блокує всі історії)

- [x] T003 Розширити `Git` (R-GIT-1, [core-api §1](contracts/core-api.md)):
  - нові `src/Arv.Core/Git/GitRunOptions.cs` і `src/Arv.Core/Git/GitRawResult.cs`;
  - у `src/Arv.Core/Git/Git.cs` перевантаження `Run(wd, GitRunOptions, params string[])` і `RunRaw(wd, GitRunOptions?, params string[])`;
  - env на виклик перекриває env конструктора, `null` видаляє змінну;
  - stdin пишеться асинхронно паралельно з читанням stdout і stderr, далі закривається;
  - `RunRaw` не нормалізує stdout (`byte[]`);
  - старий `Run` поводиться як раніше.

  Тести в `tests/Arv.Core.Tests/GitRunOptionsTests.cs`:
  - env на виклик (`git var GIT_AUTHOR_IDENT`);
  - видалення змінної;
  - stdin (`git hash-object --stdin`);
  - `RunRaw` зберігає `\r\n` блоба CRLF (`cat-file blob`);
  - великий stdin (≥ 1 MiB) без взаємного блокування.
- [x] T004 [P] Додати `public Git Git { get; }` у `src/Arv.Cli/Cli/CommandContext.cs` (той самий екземпляр, що для `Repo`/`Store`). Тест у `tests/Arv.Cli.Tests/DispatcherRepoTests.cs`: команда-заглушка бачить не-null `ctx.Git`
- [x] T005 [P] Створити `src/Arv.Core/Repo/RepoState.cs` (R-HEAD-1, [core-api §3](contracts/core-api.md)):
  - `GetHead`: спершу `rev-parse -q --verify HEAD^{commit}`, далі `symbolic-ref -q --short HEAD`;
  - `ResolveTarget`: `refs/heads/<t>^{commit}`, потім `refs/remotes/origin/<t>^{commit}`;
  - `MergeBase`;
  - тексти помилок як у [contracts/cli.md](contracts/cli.md).

  Тести в `tests/Arv.Core.Tests/RepoStateTests.cs`:
  - репозиторій без комітів, detached HEAD, звичайна гілка;
  - ціль лише в `refs/remotes/origin/main` (створити через `update-ref`);
  - тег `main` не перехоплює ціль;
  - відсутня ціль;
  - неспоріднені історії;
  - гілка = ціль → `HEAD`;
  - виклик з linked worktree.
- [x] T006 [P] Створити `src/Arv.Core/Reviews/Ids.cs`, `src/Arv.Core/Reviews/Enums.cs`, `src/Arv.Core/Reviews/Entities.cs` і `src/Arv.Core/Reviews/ReviewException.cs`:
  - `ReviewId`, `ThreadId` з `Format`/`TryParse` (regex з [data-model.md](data-model.md#ідентифікатори-fr-032), ординально, без переповнення);
  - enum-и й відображення на рядки через `switch`; невідомий рядок дає `ArvException`;
  - records `Review`, `Round`, `ReviewThread`, `Comment`, `ThreadView`, `ReviewState`, `NewThread`, `SubmitResult`;
  - `ReviewException(ReviewErrorKind, message)`.

  Тести в `tests/Arv.Core.Tests/IdsTests.cs`: `r_1`, `r_12`; відмова для `r12`, `r_0`, `r_01`, `t_3`, `""`, `r_99999999999999999999`, `R_1`, ` r_1`; round-trip усіх enum-ів.
- [x] T007 [P] Створити `src/Arv.Core/Diffs/DiffModel.cs` (records і enum-и з [data-model.md](data-model.md#модель-diff-fr-019fr-025)), `src/Arv.Core/Diffs/DiffLimits.cs` і `src/Arv.Core/Diffs/RawDiffParser.cs`. Парсер розбирає байти `diff-tree -r -z -M -l0 --raw --numstat`:
  - статуси A, M, D, R<score>, T (T як `modified`);
  - режими; шляхи (UTF-8);
  - перейменування з двома шляхами;
  - numstat, у тому числі `-\t-` для бінарних і форму перейменування `\t\0src\0dst\0`.

  Парсер пишеться без запуску git. Тести в `tests/Arv.Core.Tests/RawDiffParserTests.cs`: зафіксовані масиви байтів з такими випадками — modified, added empty, deleted, renamed R100 і R094, binary, mode only, шлях з пробілом, `é` і кирилицею, шлях з табуляцією
- [x] T008 Створити `src/Arv.Core/Storage/Migrations/0002_meta.sql` (таблиця `meta`, `store_key = lower(hex(randomblob(6)))`, [data-model.md](data-model.md#міграція-0002)) і `public string StoreKey { get; }` в `src/Arv.Core/Storage/ArvStore.cs`. Оновити тести:
  - `tests/Arv.Core.Tests/MigratorTests.cs` і `SchemaTests.cs`: версія 2, таблиця `meta`, ключ із 12 hex-символів, стабільний між відкриттями, різний у двох свіжих базах;
  - `ConcurrencyTests`: очікувана версія 2 і рівно один рядок `store_key`.

  Будь-яке інше очікування версії `1` в тестах 001 оновити

**Checkpoint**: фундамент готовий; T003 блокує T009+, T008 блокує T010.

---

## Phase 3: User Story 1 — агент подає зміни (P1) 🎯 MVP

**Goal**: `arv submit` створює рев'ю і раунди зі знімком, не чіпаючи роботи користувача.

**Independent Test**: `submit` двічі з різними станами дає два раунди й два ref-и; новий файл є в знімку; `TempGitRepo.Snapshot(excludeArvRefs: true)` не змінився.

- [x] T009 [P] [US1] Створити `src/Arv.Core/Snapshots/TempIndex.cs` і `src/Arv.Core/Snapshots/Snapshotter.cs` (R-SNAP-1…5, R-PLAT-1):
  - **Тимчасовий індекс**:
    - шлях: `Path.Combine(Path.GetTempPath(), "arv-index-" + Guid)`;
    - засів: копія `--path-format=absolute --git-path index` або `read-tree HEAD`;
    - `Dispose` видаляє файл і `.lock` з 3 повторами при `IOException`.
  - **`ComputeTree`**: `add -A -- . ":(exclude).arv"` → `rm --cached -r -q --ignore-unmatch -- .arv` → `write-tree`. Усі виклики з кореня worktree з `GIT_INDEX_FILE`. Помилка `add` дає `ArvException("cannot snapshot the work tree: <перший рядок stderr>")`.
  - **`CreateCommit`**: `commit-tree --no-gpg-sign -p <parent> -m <msg>` з `GIT_AUTHOR_NAME/EMAIL`, `GIT_COMMITTER_NAME/EMAIL` = `arv` / `arv@localhost`.
  - **Тести** в `tests/Arv.Core.Tests/SnapshotterTests.cs`:
    - новий файл у новій вкладеній теці;
    - порожній файл;
    - видалений файл;
    - `.gitignore` враховано;
    - force-added відстежуваний файл під ignore лишається;
    - staged-then-modified: у знімку робоче дерево, справжній індекс не змінився;
    - `.arv/` виключена, зокрема коли `.arv/f` закомічено;
    - детермінованість: двічі той самий хеш;
    - вкладений репозиторій без коміту → `ArvException`;
    - запуск з підтеки;
    - linked worktree;
    - репозиторій без `.git/index`;
    - працює без `user.name`/`user.email` і з `user.useConfigOnly=true`;
    - тимчасових файлів `arv-index-*` після роботи немає;
    - SC-004: `Snapshot(excludeArvRefs: true)` до і після однаковий.
- [x] T010 [US1] Створити `src/Arv.Core/Snapshots/ArvRefs.cs` (R-REF-2):
  - `RoundRef(storeKey, review, round)` → `refs/arv/<key>/r_<id>/<n>`;
  - `ReviewPrefix` з кінцевим `/`;
  - `Create(repo, git, ref, sha)` з нульовим старим значенням;
  - `Replace(repo, git, ref, newSha, oldSha)` (CAS);
  - `TryRead(ref)`;
  - `DeleteReview(prefix)` через `for-each-ref --format="delete %(refname)"` → `update-ref --stdin`;
  - `Delete(ref)`.

  Тести в `tests/Arv.Core.Tests/ArvRefsTests.cs`:
  - create-only на існуючому ref-і падає;
  - CAS із невірним old падає;
  - `DeleteReview(r_1)` не чіпає `r_10`;
  - порожнє видалення дає 0;
  - ref-и не видно в `git branch -a`.

  Залежить від T003, T008
- [x] T011 [US1] Створити `src/Arv.Core/Reviews/ReviewRepository.cs` (internal SQL) і `src/Arv.Core/Reviews/ReviewService.cs` з `Submit` і внутрішнім `SubmitTree`. Алгоритм — [research R-CONC-1](research.md#r-conc-1-конкурентність-submit):
  - **Поза блокуванням**: `GetHead`; ціль = `--target` → ціль останнього `open`/`approved` рев'ю → `main`; `ResolveTarget`; `MergeBase`; `ComputeTree`; `CreateCommit`.
  - **Під явним `BEGIN IMMEDIATE`**:
    - повторне читання;
    - конфлікт цілі → `ReviewException(Conflict)`;
    - «без змін» (`tree_hash` і `base_sha` = останній раунд) → `Unchanged`;
    - рев'ю `approved` → `open` (FR-015);
    - номер = max + 1; вставка раунду;
    - ref create-only; якщо ref існує, а рядка немає — `Replace` (сирота);
    - `COMMIT`; якщо він не вдався — `ArvRefs.Delete`.
  - **`FilesChanged`** — кількість записів `RawDiffParser` між `base_sha^{tree}` і деревом після фільтра `.arv/`.
  - **Час** — через `TimeProvider`.
  - **Тести** в `tests/Arv.Core.Tests/ReviewServiceSubmitTests.cs`:
    - перше подання: рев'ю `open`, `kind=code`, раунд 1, ref, `base_sha`/`head_sha`/`tree_hash` у базі;
    - друге подання: раунд 2 того самого рев'ю (SC-001);
    - без змін: новий раунд не створюється, навіть з іншим резюме;
    - інший `--target` → Conflict;
    - збережена ціль використовується без `--target`;
    - `origin/main` як ціль;
    - після `approved` → раунд 2 і статус `open` (рев'ю переводиться в `approved` прямим SQL у тесті, бо `SetVerdict` з'являється в US4);
    - усі `closed` → нове рев'ю;
    - сирота ref-а перезаписується;
    - збій запису ref-а не лишає рядків: у тестовому репо ставиться хук `.git/hooks/reference-transaction`, що завершується з кодом 1 для ref-ів `refs/arv/` (на Windows тест може дати `Assert.Inconclusive`, якщо хук не запускається); `Submit` кидає `ArvException`, у базі немає нового рев'ю чи раунду;
    - FR-014: другий раунд не змінює вердикт, примітку, треди й коментарі раунду 1 (треди й коментарі вставляються прямим SQL, бо `CreateThread` з'являється в US4);
    - порожнє резюме → Invalid;
    - SC-004.

  Залежить від T005, T006, T007, T009, T010
- [x] T012 [P] [US1] Створити `src/Arv.Cli/Output/ToonWriter.cs` (R-TOON-1):
  - поля верхнього рівня: string, int, bool;
  - одна таблиця `name[N]{f1,…}:` з примітивними клітинками;
  - порожня таблиця як `name: []`;
  - лапки й екранування за §7.2 і §7.1;
  - LF, кінцевий `\n`.

  Також `src/Arv.Cli/Output/NextHints.cs` з текстами з [contracts/cli.md](contracts/cli.md#next-попередні-тексти-остаточні--у-005).

  Тести в `tests/Arv.Cli.Tests/ToonWriterTests.cs`. Табличні дані з випадків `primitives.json`, `objects.json`, `arrays-tabular.json`, `arrays-primitive.json` spec v4.4.0 переписуються вручну, без завантаження:
  - `12` як рядок → `"12"`; `41-48` без лапок; `-x`, `#a`, `true`, `""`, пробіли на краях;
  - `a,b`, `a:b`, `[x]`, `\`;
  - `\n`, `\r`, `\t`, U+0001 → `\u0001`;
  - кирилиця й емодзі без змін;
  - порожня таблиця.
- [x] T013 [US1] Створити `src/Arv.Cli/Output/SubmitOutput.cs` (TOON і людський текст за [contracts/cli.md](contracts/cli.md#arv-submit)) і `src/Arv.Cli/Commands/SubmitCommand.cs`:
  - `-m` і `--message` зводяться в одне значення, обидва разом — помилка;
  - `--target`;
  - `--paths` → помилка з контракту;
  - `Format.Json` → JSON-об'єкт за [contracts/cli.md](contracts/cli.md#json-обидві-команди) через `Utf8JsonWriter` (`src/Arv.Cli/Output/JsonOutput.cs`, спільний для `submit` і `show`; FR-035a);
  - `ReviewException`/`ArvException` → код 1.

  Додати один рядок `new SubmitCommand(),` у `src/Arv.Cli/Commands/CommandRegistry.cs`.

  Тести в `tests/Arv.Cli.Tests/SubmitCommandTests.cs` через `ArvProcess`: вивід TOON нового раунду і «без змін», `--format json` (парситься `JsonDocument`, ключі й типи за контрактом), усі рядки таблиці помилок контракту, `arv --help` містить `submit`.

  Залежить від T004, T011, T012

**Checkpoint**: MVP — агент подає раунди через CLI.

---

## Phase 4: User Story 2 — diff і interdiff (P1)

**Goal**: структурований diff раунду й interdiff між раундами.

**Independent Test**: interdiff 1→2 містить рівно змінений рядок і новий файл (SC-002).

- [x] T014 [P] [US2] Створити `src/Arv.Core/Diffs/PatchParser.cs` (R-DIFF-1). Парсер:
  - ділить байти `diff-tree -p` на секції за рядками `diff --git `;
  - заголовки `@@ -a,b +c,d @@ header` (`b` і `d` за замовчуванням 1);
  - рядки ` `, `+`, `-` з номерами старої й нової сторони;
  - `\ No newline at end of file` → `NoNewlineAtEnd`;
  - `Binary files … differ` → без hunk-ів;
  - декодує UTF-8 із заміною; `\r` перед `\n` зберігає;
  - повертає довжину секції в байтах.

  Тести в `tests/Arv.Core.Tests/PatchParserTests.cs` на зафіксованих байтах: кілька hunk-ів, `@@ -0,0 +1 @@`, видалення всього файлу, CRLF, без кінцевого рядка, недопустимий UTF-8, заголовок без hunk-ів (mode only, R100, порожній доданий)
- [x] T015 [P] [US2] Створити `src/Arv.Core/Diffs/BlobLines.cs`:
  - `Count(repo, git, treeish, path)` через `RunRaw cat-file blob <treeish>:<path>`;
  - результат — кількість `\n` плюс 1, якщо файл непорожній і без кінцевого `\n`;
  - відсутній шлях → `null` (R-LINES-1).

  Тести в `tests/Arv.Core.Tests/BlobLinesTests.cs`: CRLF = 2, без кінцевого рядка = 1, порожній = 0, шлях з пробілом і кирилицею, відсутній

  Залежить від T003
- [x] T016 [US2] Створити `src/Arv.Core/Diffs/DiffEngine.cs`:
  - `Compute(repo, git, from, to)` виконує дві команди `diff-tree` з R-DIFF-1 (`-c core.quotepath=off`, `-l0`, `--no-color --no-ext-diff --no-textconv --unified=3`, patch через `RunRaw`);
  - зіставляє секції з записами за порядком; розбіжність кількості дає `ArvException`;
  - відкидає записи `.arv/`;
  - позначає `IsTooLarge`, коли `Added + Deleted > 10 000` або секція > 1 MiB (тоді hunk-и порожні);
  - `IsBinary` з numstat `-\t-`.

  Тести в `tests/Arv.Core.Tests/DiffEngineTests.cs` на `TempGitRepo`:
  - added, modified, deleted, renamed зі зміною і без;
  - binary (PNG-байти);
  - too large (10 001 рядок);
  - CRLF→LF видно як зміну;
  - шлях з пробілом, `é`, кирилицею і табуляцією;
  - без кінцевого рядка;
  - mode only;
  - `.gitattributes` `*.dat binary`;
  - user config `diff.noprefix=true`, `color.ui=always`, `diff.renames=false`, `diff.external=false` не впливає;
  - SC-004.

  Залежить від T003, T007, T014
- [x] T017 [US2] Додати в `src/Arv.Core/Reviews/ReviewService.cs`:
  - `GetRoundDiff(id, n)`: `base_sha^{tree}` → `tree_hash`;
  - `GetInterdiff(id, n, m)`: `tree_hash(n)` → `tree_hash(m)`; для `n = m` порожній результат без виклику git.

  Неіснуючий раунд → NotFound; відсутні об'єкти → `ReviewException(NotFound, "snapshot objects for r_<id> round <n> are no longer available")`.

  Тести в `tests/Arv.Core.Tests/ReviewServiceDiffTests.cs` (SC-002):
  - сценарії зміни рядка, додавання, видалення й перейменування між раундами;
  - interdiff не містить файлів, однакових в обох знімках;
  - interdiff при зміні бази містить зміни цілі (задокументована поведінка);
  - diff раунду 2 від бази містить усі зміни гілки.

  Залежить від T011, T016

**Checkpoint**: ядро видає diff для 003/004.

---

## Phase 5: User Story 3 — агент читає стан (P1)

**Goal**: `arv show [id]` у формі §4.3 з кодами 0/1/2.

**Independent Test**: рев'ю з двома тредами, один з яких закритий; `show` показує лише відкритий і дає код за вердиктом.

- [x] T018 [US3] Додати в `src/Arv.Core/Reviews/ReviewService.cs` (і в `ReviewRepository.cs`):
  - `FindForBranch(branch)`: спершу `open`/`approved`, інакше рев'ю з найбільшим id, інакше `null`;
  - `Get(id)` → `ReviewState`: раунди за номером, треди за id з коментарями за id.

  Тести в `tests/Arv.Core.Tests/ReviewServiceReadTests.cs`; треди й коментарі вставляються прямим SQL, бо операції US4 ще немає. Залежить від T011
- [x] T019 [US3] Створити `src/Arv.Cli/Output/ShowOutput.cs` (TOON і людський текст за [contracts/cli.md](contracts/cli.md#arv-show)) і `src/Arv.Cli/Commands/ShowCommand.cs`:
  - без id береться поточна гілка (`RepoState.GetHead`, detached → помилка);
  - з id — `ReviewId.TryParse`;
  - коди: `approved`/`pending` → 0, `changes_requested` → 2, помилки → 1;
  - `lines` пишеться як `N` або `N-M`;
  - лише відкриті треди; `body` — перший коментар;
  - `threads: []`;
  - `--format json` через `JsonOutput` (FR-035a).

  Рядок `new ShowCommand(),` у `CommandRegistry.cs`. Тести в `tests/Arv.Cli.Tests/ShowCommandTests.cs`:
  - TOON з тредами;
  - JSON з тредами і без (парситься `JsonDocument`; `lines` — рядок; кирилиця без `\u`-екранування);
  - тіло з комою, лапками й переносом рядка;
  - порожній перелік;
  - людський текст (через внутрішньопроцесний `Dispatcher` з `stdoutIsRedirected=false`);
  - коди 0/0/2;
  - закрите рев'ю;
  - «рев'ю немає» → 1;
  - неправильний і неіснуючий id;
  - detached без id.

  Залежить від T012, T013 (реєстр), T018

**Checkpoint**: агент бачить стан рев'ю.

---

## Phase 6: User Story 4 — доменні операції (P2)

**Goal**: треди, коментарі, статуси, урок, вердикт і закриття з правилами §4.1.

**Independent Test**: повний цикл submit → тред → коментар → `changes_requested` → submit 2 → коментар агента → resolved → `approved` (SC-008).

- [x] T020 [US4] Додати в `src/Arv.Core/Reviews/ReviewService.cs` і `ReviewRepository.cs` операції `CreateThread` (FR-026) і `AddComment` (FR-028).
  - **`CreateThread`**:
    - перевіряє рев'ю (не `closed`), раунд, файл у `GetRoundDiff`, не бінарний;
    - сторона: `added` → лише `new`, `deleted` → лише `old`; для `old` у перейменованого файлу береться `OldPath`;
    - діапазон перевіряється через `BlobLines`: `new` — за `tree_hash`, `old` — за `base_sha^{tree}`;
    - тред і перший коментар вставляються в одній транзакції.
  - **`AddComment`**: `round_id` = останній раунд на момент запису.

  Тести в `tests/Arv.Core.Tests/ReviewServiceThreadTests.cs`: усі відмови з FR-026 і FR-028, кожна окремим тестом, з перевіркою, що в базі нічого не з'явилося. Додатково: тред на раунді 1 після появи раунду 2 (дозволено), коментар прив'язується до раунду 2.

  Залежить від T015, T017, T018
- [x] T021 [US4] Додати в `src/Arv.Core/Reviews/ReviewService.cs` і `ReviewRepository.cs` операції `SetThreadStatus`, `SetLesson` (FR-029), `SetVerdict` (FR-030, FR-017, перехід `approved → open` при заміні вердикту за OQ-6) і `Close` (FR-017, FR-018: статус `closed` + `ArvRefs.DeleteReview`, рядки лишаються).

  Тести в `tests/Arv.Core.Tests/ReviewServiceVerdictTests.cs`:
  - кожен дозволений і заборонений перехід;
  - вердикт не на останньому раунді → Invalid;
  - `pending` як вердикт → Invalid;
  - будь-яка зміна закритого рев'ю → Conflict;
  - після `Close` немає ref-ів `refs/arv/<key>/r_<id>/`, а `r_<id>0` не зачеплено;
  - SC-008: повний цикл з Independent Test.

  Залежить від T020

**Checkpoint**: API ядра готове для 003 і 005 ([core-api.md](contracts/core-api.md)).

---

## Phase 7: User Story 5 — кілька процесів (P2)

**Goal**: SC-005 і SC-006.

**Independent Test**: 5 повторів поспіль зелені.

- [x] T022 [P] [US5] Створити `tests/Arv.Core.Tests/ReviewServiceConcurrencyTests.cs` (SC-006, частина ядра): 10 потоків, кожен зі своїм `ReviewService` і `ArvStore`, через `Barrier` викликають `SubmitTree` з 10 різними заздалегідь записаними деревами (`git hash-object -w` + `mktree`) в одне рев'ю. Перевірити: номери 1…10 без пропусків і повторів; рівно одне рев'ю `open`; рівно 10 ref-ів, кожен вказує на коміт свого дерева. 5 повторів через `DataRow`. Залежить від T011
- [x] T023 [P] [US5] Створити `tests/Arv.Cli.Tests/MultiProcessTests.cs`. Скрізь 5 повторів через `DataRow`, процеси стартують після спільного сигналу (`Barrier` перед `Process.Start`).
  - **SC-005**: 10 процесів `arv show` на свіжому репозиторії з комітом і гілкою, без `.arv/`. Очікування:
    - кожен має код 1 і stderr «no review for branch»;
    - жодного stderr з `database`/`locked`/`SQLite`;
    - `user_version` — остання версія; схема створена один раз (одна таблиця кожного імені).
  - **SC-006, частина CLI**: 10 процесів `arv submit -m x` того самого стану. Очікування:
    - усі мають код 0;
    - рівно один вивід без `unchanged`;
    - одне рев'ю, один раунд, один ref.

  Залежить від T013, T019

---

## Phase 8: Polish & критерії готовності

- [x] T024 [P] Створити `tests/Arv.Cli.Tests/DoneCriteriaTests.cs`: наскрізні тести критерію готовності плану через процеси `arv` і перевірку ref-ів і `ReviewService` на тому самому репозиторії:
  - SC-001: два `submit` → два раунди;
  - SC-002: interdiff 1→2 через `ReviewService.GetInterdiff`;
  - SC-003: новий файл у новій теці є в `git ls-tree -r` ref-а раунду 1, `.gitignore`-файлу і `.arv/` там немає.

  Залежить від T017, T019
- [x] T025 [P] Доповнити `tests/Arv.Cli.Tests/WorkTreeUntouchedTests.cs`: `submit`, повторний `submit`, `show` з різних станів (staged, unstaged, untracked, ignored). Порівняння через `Snapshot(excludeArvRefs: true)` (SC-004). Залежить від T013, T019
- [x] T026 Оновити `specs/001-foundation/contracts/extension-points.md`: §2 `CommandContext.Git`; §3 `Git.Run(options)`, `RunRaw`, `GitRunOptions`; §4 `ArvStore.StoreKey` і міграція 0002 (OQ-5); §6 `TempGitRepo.Snapshot(excludeArvRefs)`, `Commit`, `SwitchNewBranch`. Звірити [contracts/core-api.md](contracts/core-api.md) з фактичними сигнатурами, а розбіжності виправити в контракті або в коді (FR-039)
- [x] T027 Перевірка SC-007: тест `tests/Arv.Cli.Tests/PerformanceTests.cs` (1 000 файлів, 50 змінених: `submit` < 2 с, `show` < 300 мс; `[TestCategory("perf")]`, межі ×3 для debug-збірки, точний замір — з AOT-бінарника вручну за [quickstart.md](quickstart.md))
- [x] T028 Фінальна перевірка оркестратором:
  - `dotnet build` і `dotnet test -p:ArvSkipWeb=true` — 0 попереджень, усе зелене;
  - `ARV_PUBLISH_TEST=1` і `dotnet publish src/Arv.Cli -c Release -r osx-arm64` — 0 `IL[0-9]{4}`;
  - сценарій 3 з [quickstart.md](quickstart.md) на AOT-бінарнику;
  - перевірити diff кожної задачі (звіт субагента не є доказом).

---

## Dependencies & Execution Order

```text
T001 → T002
T003 ─┬─────────────────────────────┐
T004 ─┤ (паралельно з T003)          │
T005 ─┤                              │
T006 ─┤                              │
T007 ─┤                              │
T008 ─┘ (OQ-5)                       │
T009 (T003) ─┐                       │
T010 (T003,T008) ─┤                  │
T012 ─────────────┤                  │
T011 (T005,T006,T007,T009,T010) ─→ T013 (T004,T012) ─→ US1 ✔
T014 ─┐  T015 (T003)
T016 (T003,T007,T014) ─→ T017 (T011,T016) ─→ US2 ✔
T018 (T011) ─→ T019 (T012,T013,T018) ─→ US3 ✔
T020 (T015,T017,T018) ─→ T021 ─→ US4 ✔
T022 (T011), T023 (T013,T019) ─→ US5 ✔
T024 (T017,T019), T025 (T013,T019), T026, T027 ─→ T028
```

- US1 → US2 → US3 ідуть послідовно, бо спільний `ReviewService.cs`. Їхні незалежні частини
  (`ToonWriter`, `PatchParser`, `BlobLines`) йдуть паралельно.
- `ReviewService.cs` і `ReviewRepository.cs` змінюють T011, T017, T018, T020 і T021. Ці задачі
  виконуються строго послідовно, однією «лінією».
- `CommandRegistry.cs` змінюють T013 і T019 (по одному рядку), послідовно.

## Parallel Execution Examples

| Хвиля | Субагенти паралельно (непересічні файли) |
|---|---|
| 1 (після T001–T002) | T003 (`Git/*`, `GitRunOptionsTests`) · T004 (`CommandContext`, `DispatcherRepoTests`) · T005 (`RepoState*`) · T006 (`Reviews/Ids,Enums,Entities,ReviewException`, `IdsTests`) · T007 (`Diffs/DiffModel,DiffLimits,RawDiffParser`, тести) · T012 (`Output/ToonWriter,NextHints`, тести) · T014 (`Diffs/PatchParser`, тести) |
| 2 | T008 (`Storage/*`, тести міграцій, OQ-5) · T009 (`Snapshots/TempIndex,Snapshotter`, тести) · T015 (`Diffs/BlobLines`, тести) |
| 3 | T010 → T011 (лінія `Reviews/*`) · паралельно T016 (`Diffs/DiffEngine`, тести) |
| 4 | T013 → T017 → T018 → T019 → T020 → T021 (лінія) · паралельно T022 після T011 |
| 5 | T023 · T024 · T025 · T026 · T027, потім T028 |

## Implementation Strategy

1. **MVP = US1** (T001–T013): `submit` з раундами, знімками й ref-ами. Перевірка: SC-001, SC-003,
   SC-004.
2. **US2**: diff і interdiff (SC-002) закривають критерій готовності разом з US1.
3. **US3**: `show` для агента.
4. **US4**: API для 003 і 005.
5. **US5 і Polish**: SC-005…SC-009 і оновлення контрактів 001.

`ArvRefs.RoundRef` — єдине місце формату ref-а.
