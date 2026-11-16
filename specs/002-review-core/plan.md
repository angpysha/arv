# Implementation Plan: Review Core

**Branch**: `002-review-core` | **Date**: 2026-11-16 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/002-review-core/spec.md`

## Summary

Ядро рев'ю `arv` поверх фундаменту 001.

- **Знімок робочого дерева.** Тимчасовий індекс засівається копією справжнього, потім
  виконуються `add -A`, `rm --cached .arv`, `write-tree` і `commit-tree`. Знімок зберігається як
  ref у `refs/arv/`.
- **Рев'ю і раунди** з правилами переходів §4.1 і серіалізацією `submit` через `BEGIN IMMEDIATE`.
- **Структурований diff і interdiff** між деревами через `git diff-tree`, з лімітами й бінарними
  файлами за OQ-1.
- **Доменні операції** над тредами, коментарями, вердиктом і закриттям рев'ю для 003 і 005.
- **Команди `arv submit` і `arv show`** з виводом у формі §4.3 через мінімальний TOON-записувач
  (OQ-2).

Технічні рішення перевірено на реальному git, див. [research.md](research.md).

## Питання до власника (контрольна точка 2)

Усі три питання закрито рішенням власника 2026-11-16 (варіант **A** для кожного) і перенесено в
`docs/plan.md` §4.1–4.3, §9 і в спеку (FR-004, FR-017, FR-030, FR-035a, FR-041).

| № | Питання | Рекомендація | Альтернативи |
|---|---|---|---|
| **OQ-5** | У кожного worktree своя база, тож `r_1` повторюється, а `refs/arv/` спільний для всіх worktree репозиторію. Ref-и з різних worktree перетинаються: create-only падає, звичайний `update-ref` перезаписує чужий знімок (R-REF-1, перевірено) | **A**: ref `refs/arv/<store>/r_<id>/<n>`, де `<store>` — 12 hex-символів, згенерованих міграцією `0002_meta` (нова таблиця `meta`, §4.1) при створенні бази. Змінюються §4.1 і §4.2 | **B**: `refs/worktree/arv/...`. Відкинуто: `gc --prune=now` з іншого worktree видаляє об'єкти таких ref-ів (перевірено, об'єкт зник). **C**: ключ з імені worktree. Відкинуто: ім'я повторюється після `worktree prune` |
| **OQ-7** | Конституція III: кожна команда MUST мати «JSON за прапорцем». OQ-2 (прийнятий) відклав `--format json` до 005, а це суперечить MUST, що не було помічено на КТ1 | **A**: JSON для `submit` і `show` у 002 через System.Text.Json source generator (BCL, без нової залежності, той самий підхід, що вже закладено для 003); форма полів та сама, що в TOON; 005 лишаються загальний TOON-енкодер, остаточні `next`, `wait`, `reply` | **B**: тимчасове відхилення до 005, записане в Complexity Tracking з погодженням власника |
| **OQ-6** | Повторний вердикт останнього раунду (FR-030): якщо `approved` замінено на `changes_requested`, у якому статусі рев'ю? У §4.1 немає переходу назад | **A**: рев'ю повертається в `open` (новий рядок у переходах §4.1) | **B**: заборонити міняти вердикт після `approved` (людина не може передумати без нового раунду) |

JSON (OQ-7) пишеться через `Utf8JsonWriter` з System.Text.Json (частина BCL, без рефлексії,
сумісний з AOT); форми маленькі й фіксовані, source generator не потрібен.

## Technical Context

**Language/Version**: C# latest, .NET 11 (SDK 11.0.100, як у 001).

**Primary Dependencies**: нових немає (принцип VI). Використовуються `Microsoft.Data.Sqlite.Core`
і SQLitePCLRaw з 001, git CLI ≥ 2.31 (через `rev-parse --path-format=absolute`) і BCL.
TOON-записувач — власний, близько 150 рядків, лише для однієї форми (R-TOON-1). Загальний
енкодер і вибір пакета лишаються 005.

**Storage**: `.arv/arv.db` (001). Таблиці v1 без змін. `0002_meta` додає таблицю `meta` зі `store_key` (OQ-5)
([data-model.md](data-model.md)). Знімки зберігаються як об'єкти git під `refs/arv/`.

**Testing**: MSTest 4.5.3. Тести ядра працюють на `TempGitRepo` (реальний git, без моків).
Тести CLI запускають процеси через `ArvProcess`. Багатопроцесні тести SC-005 і SC-006 мають
по 5 повторів.

**Target Platform**: macOS arm64 перевіряється локально. Windows x64 перевіряє CI після
створення GitHub-репозиторію. Код пишеться з урахуванням Windows (R-PLAT-1, FR-038), але робота
на Windows не стверджується.

**Project Type**: CLI і бібліотека ядра.

**Performance Goals**: `submit` < 2 с на 1 000 файлів з 50 зміненими (виміряно 0,08 с на сам
знімок); `show` < 300 мс (SC-007).

**Constraints**:
- 0 IL2xxx/IL3xxx і 0 MSBuild-попереджень (TWAE з 001).
- Жодних змін поза `.arv/` і `refs/arv/` (SC-004).
- Без мережі.
- Без рефлексії: переліки відображаються через `switch`.

**Scale/Scope**: близько 25 нових C#-файлів продакшн-коду, одна умовна міграція, близько 120
нових тестів.

## Constitution Check

*GATE: перевірено до Phase 0 і повторно після Phase 1.*

| Принцип | Як дотримано | Статус |
|---|---|---|
| I. Local-first | лише локальний `git` і SQLite; ціль шукається серед локальних ref-ів і `refs/remotes/origin`, без fetch; фікстури TOON вбудовано в тести, без завантаження | ✔ |
| II. AOT без компромісів | нових пакетів немає; переліки через `switch`; моделі diff — records без поліморфізму (готові до STJ source gen у 003); тест публікації 001 рахує `IL[0-9]{4}` | ✔ |
| III. Агент — користувач першого класу | `submit` і `show` мають TOON-вивід у формі §4.3, коди 0/1/2, поле `next` ([contracts/cli.md](contracts/cli.md)). **Але** принцип вимагає «JSON за прапорцем» для кожної команди, а OQ-2 відклав `--format json` до 005 | ✔ після OQ-7 = A: `--format json` для `submit` і `show` (FR-035a) |
| IV. Не чіпати роботу користувача | справжній індекс, дерево й гілки не змінюються; тест SC-004 перевіряє це на кожному сценарії; постійні службові дані лише в `.arv/` і `refs/arv/`. Тимчасовий індекс на мить (за один `submit`) лежить в OS temp поза `.arv/` і видаляється у `finally`. Під `.arv/` він з'являвся б у `git status` користувача, бо `.arv/.gitignore` з 001 перелічує лише файли бази (R-SNAP-2) | ✔ (з поясненням) |
| V. Гейт не залежить від агента | `ComputeTree` детермінований і публічний, на ньому будує 006; апрув прив'язаний до `tree_hash` раунду | ✔ (основа для 006) |
| VI. Мінімум залежностей | нових залежностей немає | ✔ |
| VII. Тести на реальному git | усі тести знімків, diff і submit працюють на `TempGitRepo`; є тест на кожен критерій готовності (SC-001…SC-003) | ✔ |
| Делегування субагентам | дослідження Phase 0 виконали субагенти; ключові твердження (gc і `refs/worktree`, `.arv` у засіяному індексі) відтворено оркестратором; реалізацію за `[P]` буде роздано субагентам хвилями з непересічними файлами ([tasks.md](tasks.md#parallel-execution-examples)) | ✔ |

Відхилення III (`--format json`) усунуто рішенням OQ-7. Зміни §4.1 і §4.2 (OQ-5, OQ-6) погоджено власником.

## Project Structure

### Documentation (this feature)

```text
specs/002-review-core/
├── spec.md
├── owner-questions.md           # OQ-1…OQ-4 (закрито на КТ1)
├── plan.md                      # цей файл; OQ-5, OQ-6 (КТ2)
├── research.md                  # Phase 0
├── data-model.md                # Phase 1
├── quickstart.md                # Phase 1
├── contracts/
│   ├── cli.md                   # submit, show: вивід, коди, помилки
│   └── core-api.md              # публічне API ядра для 003/005/006
├── checklists/requirements.md
└── tasks.md                     # Phase 2
```

### Source Code (repository root)

```text
src/Arv.Core/
├── Git/
│   ├── Git.cs                   # + Run(options), RunRaw (R-GIT-1)
│   ├── GitRunOptions.cs         # нове
│   └── GitRawResult.cs          # нове
├── Repo/
│   └── RepoState.cs             # нове: HEAD, ціль, merge-base (R-HEAD-1)
├── Storage/
│   ├── ArvStore.cs              # + StoreKey (OQ-5)
│   └── Migrations/0002_meta.sql # нове (OQ-5)
├── Snapshots/
│   ├── Snapshotter.cs           # ComputeTree, CreateCommit (R-SNAP-1…5)
│   ├── TempIndex.cs             # життєвий цикл тимчасового індексу (R-SNAP-2)
│   └── ArvRefs.cs               # імена, create-only, сироти, видалення (R-REF-2)
├── Diffs/
│   ├── DiffModel.cs             # TreeDiff, FileDiff, DiffHunk, DiffLine, enums
│   ├── DiffLimits.cs
│   ├── RawDiffParser.cs         # -z --raw --numstat
│   ├── PatchParser.cs           # секції й hunk-и
│   ├── DiffEngine.cs            # складання, фільтр .arv/, ліміти
│   └── BlobLines.cs             # кількість рядків блоба (R-LINES-1)
└── Reviews/
    ├── Ids.cs                   # ReviewId, ThreadId
    ├── Enums.cs                 # ReviewStatus, Verdict, ThreadType, ThreadStatus, Side, Author + відображення
    ├── Entities.cs              # Review, Round, ReviewThread, Comment, ReviewState, ThreadView, NewThread, SubmitResult
    ├── ReviewException.cs
    ├── ReviewRepository.cs      # internal: SQL
    └── ReviewService.cs         # доменні операції, Submit (R-CONC-1)

src/Arv.Cli/
├── Cli/CommandContext.cs        # + Git
├── Commands/
│   ├── CommandRegistry.cs       # + 2 рядки
│   ├── SubmitCommand.cs
│   └── ShowCommand.cs
└── Output/
    ├── ToonWriter.cs            # мінімальний, R-TOON-1
    ├── NextHints.cs             # тексти next
    ├── JsonOutput.cs            # --format json через Utf8JsonWriter (OQ-7)
    ├── SubmitOutput.cs          # toon/human
    └── ShowOutput.cs            # toon/human

tests/Arv.Core.Tests/
├── GitRunOptionsTests.cs        # env на виклик, видалення змінної, stdin, RunRaw без нормалізації
├── RepoStateTests.cs
├── SnapshotterTests.cs          # нові файли, ignore, staged+modified, .arv, детермінованість, вкладене репо, SC-004
├── ArvRefsTests.cs              # create-only, сирота, видалення з префіксом r_1 / r_10
├── RawDiffParserTests.cs        # на зафіксованих байтах виводу git
├── PatchParserTests.cs
├── DiffEngineTests.cs           # added/modified/deleted/renamed/binary/too large/CRLF/unicode/no newline
├── IdsTests.cs
├── ReviewServiceSubmitTests.cs  # SC-001, FR-011…FR-015, SC-003
├── ReviewServiceDiffTests.cs    # SC-002 interdiff
├── ReviewServiceThreadTests.cs  # FR-026…FR-029 і відмови
├── ReviewServiceVerdictTests.cs # FR-017, FR-030, close, FR-018
├── ReviewServiceConcurrencyTests.cs # SC-006, частина ядра (потоки, SubmitTree)
└── MigratorTests.cs / SchemaTests.cs # + 0002 (OQ-5)

tests/Arv.Cli.Tests/
├── ToonWriterTests.cs           # правила §7.2/§7.1, вибрані фікстури spec v4.4
├── SubmitCommandTests.cs        # процеси, коди, вивід
├── ShowCommandTests.cs
├── MultiProcessTests.cs         # SC-005 (10× show на свіжій базі), SC-006 (10× submit)
├── DoneCriteriaTests.cs         # SC-001…SC-003 наскрізно через CLI
└── WorkTreeUntouchedTests.cs    # + submit/show (без refs/arv/ у порівнянні)
```

**Structure Decision**: структура з розділу 3 плану. Нові простори імен ядра —
`Snapshots`, `Diffs`, `Reviews`. `TempGitRepo.Snapshot()` з 001 отримує параметр, що виключає
`refs/arv/` з порівняння, бо `submit` легально додає ref-и (SC-004).

## Ключові рішення дизайну

1. **Знімок** (R-SNAP-1…5). Послідовність:
   - `--git-path index` → копія в OS temp або `read-tree HEAD`;
   - `add -A -- . ":(exclude).arv"`;
   - `rm --cached -r -q --ignore-unmatch -- .arv`;
   - `write-tree`.

   Усі виклики йдуть з кореня worktree з `GIT_INDEX_FILE` на один виклик. `TempIndex` видаляє
   файл і `.lock` у `Dispose` з повторами.
2. **Коміт і ref** (R-SNAP-4, R-REF-2):
   - коміт: `commit-tree --no-gpg-sign` з фіксованою ідентичністю `arv <arv@localhost>`;
   - ref: create-only з нульовим старим значенням;
   - сирота під блокуванням бази перезаписується через CAS.
3. **Submit** (R-CONC-1). Кроки поза блокуванням: HEAD, ціль, база, дерево, коміт. Під
   `BEGIN IMMEDIATE`: повторне читання, правило «без змін», рев'ю, номер, раунд, ref, `COMMIT`.
   Якщо `COMMIT` не вдався, ref видаляється. Ціль за замовчуванням береться так: `--target`, потім
   ціль наявного рев'ю, потім `main`.
4. **Diff** (R-DIFF-1):
   - Рахується між деревами з бази: `base_sha^{tree}` → `tree_hash`, а для interdiff
     `tree_hash(n)` → `tree_hash(m)`.
   - Дві команди `diff-tree`: `-z --raw --numstat` дає перелік, `-p` дає patch через `RunRaw`.
     Patch зіставляється з переліком за порядком.
   - Шляхи беруться лише з `-z`.
   - Записи `.arv/` відкидаються.
   - Ліміти: 10 000 рядків або 1 MiB на секцію.
   - Текст декодується як UTF-8 із заміною недопустимих байтів; `\r` зберігається.
5. **Якір треда** (FR-026):
   - Перелік файлів береться з diff раунду.
   - Кількість рядків сторони рахується з блоба (`cat-file blob <tree>:<path>`): для `new` це
     дерево знімка, для `old` — дерево бази, і для `old` використовується `OldPath`, якщо файл
     перейменовано.
   - Бінарний файл відхиляється. Завеликий файл дозволений, бо рядки існують.
6. **Транзакції**. Кожна операція `ReviewService` — це одне з'єднання і одна транзакція
   `BEGIN IMMEDIATE` для записів. Читання йдуть без явної транзакції, WAL дає узгоджений знімок
   на один запит.
7. **Вивід CLI** ([contracts/cli.md](contracts/cli.md)):
   - Внутрішній `ToonWriter`: поля верхнього рівня й одна таблиця.
   - `Human` використовується, коли stdout — термінал.
   - `--format json`: ті самі поля одним об'єктом через `Utf8JsonWriter` (OQ-7).
8. **Ідентичність процесу** (R-GIT-2). Виклики знімка явно задають `GIT_INDEX_FILE` і
   `GIT_AUTHOR_*`/`GIT_COMMITTER_*`. Інші успадковані `GIT_*` не чіпаються (вирішує 006).
9. **Час**. `created_at` записується через `UtcTimestamp.Format(TimeProvider.GetUtcNow())`, щоб
   тести мали керований час.

## Ризики

| Ризик | Пом'якшення |
|---|---|
| Windows не перевірено локально (autocrlf, fileMode, блокування temp-файлів) | засів копією індексу (R-PLAT-1), повтори видалення, CI `windows-2025` після першого пушу; Windows-специфічні тести роблять `Assert.Inconclusive` на macOS |
| `arv`, запущений з git-хука, успадковує `GIT_DIR`/`GIT_INDEX_FILE` | 002 явно задає `GIT_INDEX_FILE` для знімка; поведінку в хуках вирішує 006 (R-GIT-2) |
| `refs/arv/` пушиться через `push --mirror` | записано в research; це рідкісний сценарій; документація в 006 (`arv init`) |
| `reference-transaction` хук користувача запускається на кожен `update-ref` | прийнятно; помилка хука дає помилку `submit` з кодом 1 |
| Ref-и видалених worktree лишаються сиротами | нешкідливі, лише тримають об'єкти; прибирання поза 002 |
| Зміна спільного `Git`/`CommandContext` | 002 іде строго послідовно (§6 плану); контракт 001 оновлюється тією самою задачею |
| Різні `autocrlf` між машинами дають різний `tree_hash` | гейт порівнює на одній машині; записано в R-PLAT-1 |

## Complexity Tracking

Порушень конституції немає.
