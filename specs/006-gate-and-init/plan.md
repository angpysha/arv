# Implementation Plan: Gate and Init

**Branch**: `claude/006-gate-and-init-aa51b0` | **Date**: 2026-11-17 | **Spec**: [spec.md](spec.md)
**Input**: Feature specification from `specs/006-gate-and-init/spec.md`

## Summary

`arv gate` вирішує, чи відповідає те, що агент збирається закомітити, запушити або показати в PR,
апрувленому дереву останнього раунду (принцип V). Три входи: `arv gate` (стан робочого дерева),
`arv gate --hook` (JSON хука Claude Code / Copilot зі stdin, fail-closed, контракт R-OUT-1) і
`arv gate --pre-push` (рядки git). Розпізнавання команд робить власний лексер; порівняння дерев
відкидає `.arv/` і рахує передбачене дерево коміту на копії індексу (R-TREE-1). `arv init` пише
`.gitignore`-блок, `.claude/settings.json`, `.github/hooks/arv.json`, блок `AGENTS.md` і, з
`--git-hook`, `pre-push`; ідемпотентно і без глобальних змін.

## Technical Context

**Language/Version**: C# / .NET 11 (SDK 11.0.100), Native AOT
**Primary Dependencies**: немає нових; `System.Text.Json` (`JsonDocument`, `JsonNode`, `Utf8JsonWriter`), git CLI через `Arv.Core.Git`
**Storage**: читання `.arv/arv.db` через `ReviewService` (002); нових таблиць і міграцій немає
**Testing**: MSTest (як у 001/002), `TempGitRepo`, apphost `arv` через процес; реальний git, без моків
**Target Platform**: macOS arm64 (перевіряється); Windows x64 (код сумісний, перевіряє CI пізніше); Linux не блокується
**Project Type**: CLI (один бінарник)
**Performance Goals**: хук без gated-дії ≤ 50 мс (медіана, AOT); рішення для commit на 1 000 файлів ≤ 2 с
**Constraints**: нуль AOT/trim-попереджень; не змінювати робоче дерево, індекс, гілки, коміти (крім файлів `init`); нуль мережі
**Scale/Scope**: 2 команди, ~10 нових файлів у `Arv.Core/Gate`, ~8 у `Arv.Cli`, ~12 тестових файлів

## Constitution Check

| Принцип | Як дотримано |
|---|---|
| I Local-first | гейт і `init` не ходять у мережу; push-перевірка — лише локальні ref-и (`--remotes`, `@{u}`) |
| II AOT | `JsonDocument`/`JsonNode`/`Utf8JsonWriter` без серіалізатора; лексер без `Regex`; перевірка `ARV_PUBLISH_TEST=1` |
| III Агент першого класу | `arv gate` — TOON/JSON/людський, коди 0/2/1, `next`; `--hook` — контракт інструментів агентів (виняток погоджено, OQ-6, `docs/plan.md` §4.3) |
| IV Не чіпати роботу | дерева — лише через тимчасовий індекс (`git write-tree` на справжньому індексі заборонений, R-TREE-1); `init` — явний виняток принципу, змінює лише перелічені файли конфігурації |
| V Гейт | хуки + хеш дерева; без демона; fail-closed у `--hook`; невизначений стан → закрито |
| VI Залежності | нових немає |
| VII Реальний git | усі правила гейта тестуються на тимчасових репозиторіях; тест критерію готовності (`GateDoneCriteriaTests`) + жива перевірка |

Порушень немає; Complexity Tracking порожній.

## Project Structure

### Documentation (this feature)

```text
specs/006-gate-and-init/
├── spec.md, owner-questions.md, plan.md, research.md, data-model.md, quickstart.md
├── contracts/cli.md          # arv gate, arv init: виводи, причини, коди
├── contracts/hook-files.md   # канонічний вміст файлів init
├── checklists/requirements.md
└── tasks.md
```

### Source Code

```text
src/Arv.Core/Gate/                      # НОВА тека; наявні файли Arv.Core не змінюються
├── ShellLexer.cs                       # рядок → прості команди / Unresolvable (R-LEX-1)
├── CommandAnalyzer.cs                  # прості команди → GatedAction[] (рекурсія, префікси, git-опції, аліаси)
├── GatedAction.cs                      # records: CommitAction, PushAction, PullRequestAction, TamperAction, UnresolvableAction
├── GateDecision.cs                     # Open/Closed, review, round, reason, next
├── GateReasons.cs                      # тексти reason/next з contracts/cli.md
├── TreeNormalizer.cs                   # WithoutArv(tree), PredictCommitTree(...) поверх TempIndex
├── ApprovalLookup.cs                   # апрувлений стан гілки без створення .arv/
├── ProjectScope.cs                     # спільний git-каталог проєкту (R-SCOPE-1)
├── GateEvaluator.cs                    # рішення для робочого дерева, commit, push, PR
├── PrePushEvaluator.cs                 # рядки pre-push (R-PUSH-1)
└── ProtectedPaths.cs                   # захищені файли і слова (FR-024, FR-025)

src/Arv.Cli/
├── Commands/GateCommand.cs             # arv gate [--hook | --pre-push]; шви stdin/env у конструкторі
├── Commands/InitCommand.cs             # arv init [--git-hook]
├── Commands/CommandRegistry.cs         # +2 рядки (Gate, Init)
├── Hooks/HookInput.cs                  # JSON хука → HookEvent (обидві форми)
├── Hooks/HookResponse.cs               # JSON-відмова (R-OUT-1)
├── Output/GateOutput.cs                # TOON/JSON/людський для arv gate
├── Output/InitOutput.cs                # TOON/JSON/людський для arv init
└── Init/                               # ClaudeSettingsFile, CopilotHooksFile, MarkedBlock (AGENTS.md, .gitignore), PrePushHookFile, PathProbe, HookTemplates

tests/Arv.Core.Tests/
├── ShellLexerTests.cs, CommandAnalyzerTests.cs (таблиця ≥ 40 команд, SC-003)
├── TreeNormalizerTests.cs, ApprovalLookupTests.cs, ProjectScopeTests.cs
├── GateEvaluatorCommitTests.cs, GateEvaluatorPushTests.cs, PrePushEvaluatorTests.cs
└── TestSupport/GateRepo.cs             # нове: репо з апрувленим раундом (поверх TempGitRepo + ReviewService)

tests/Arv.Cli.Tests/
├── GateCommandTests.cs                 # in-process: TOON/JSON/коди, --hook контракт, fail-closed
├── GateHookProcessTests.cs             # apphost: stdin Claude/Copilot payload, BOM, CRLF
├── InitCommandTests.cs                 # файли, злиття, ідемпотентність, помилки, без глобальних змін
├── PrePushHookTests.cs                 # справжній git push у bare-remote з встановленим хуком
├── GateDoneCriteriaTests.cs            # критерій готовності: init → deny → approve → allow → real commit
├── GatePerformanceTests.cs             # SC-004 (за ARV_PERF_TEST=1 на AOT-бінарнику, як PerformanceTests)
└── TestSupport/ArvStdinProcess.cs      # нове: запуск apphost зі stdin і env
```

**Structure Decision**: доменна логіка гейта — у новій теці `Arv.Core/Gate` (план §3: ядро — домен і
git), бо їй потрібен `internal` `TempIndex` і вона тестується без CLI. Наявні файли `Arv.Core` не
змінюються. CLI-частина — окремі файли в `Commands/`, `Hooks/`, `Init/`, `Output/` і два рядки в
`CommandRegistry.cs`. `ConsoleIo`, `CommandContext`, `ArvProcess`, `ToonWriter` не змінюються:
`GateCommand` отримує `Func<Stream>` для stdin і `Func<string,string?>` для змінних середовища через
конструктор (реєстр використовує типові).

## Ключові рішення дизайну

1. **Потік `--hook`**: прочитати stdin повністю (ліміт 1 MiB) → `HookInput.Parse` → для кожного
   рядка (`command`, `input`) `CommandAnalyzer` → якщо немає gated/tamper/unresolvable дій і шляхів
   редагування до захищених файлів — вихід 0 без git. Інакше: цільовий каталог (FR-021) → чи це
   репозиторій проєкту (`ProjectScope`) → `GateEvaluator` для кожної дії; перша відмова виграє.
   Усе в `try/catch (Exception)` → відмова «the arv gate failed».
2. **Аліаси**: аналізатор отримує `Func<string /*dir*/, IReadOnlyDictionary<string,string>> aliasResolver`,
   який викликає `git config --get-regexp ^alias\.` лише для невідомих підкоманд; без репозиторію —
   аліасів немає.
3. **Відтворення `git add`**: `CommitAction` несе список попередніх `git add`-сегментів (аргументи +
   каталог виконання). Інші сегменти перед commit → `CommitAction.BlockingSegment`.
4. **Apруv**: `ApprovalLookup` не створює `.arv/`: немає `.arv/arv.db` → «no review»; інакше
   `ArvStore.Open` + `ReviewService.FindForBranch`.
5. **Порядок перевірок commit**: `--dry-run` → форма (FR-014, `add -p/-i/-e`, сегменти) → гілка/`HEAD` →
   стан рев'ю → передбачене дерево → знімок. Форма закриває незалежно від стану, тож іде першою (дешево й
   без git).
6. **Push у хуку**: розбір позиційних аргументів: 0 → upstream поточної гілки; 1 → remote; 2 → remote +
   refspec, де джерело `HEAD` або поточна гілка (з `+` дозволено як force). Інші прапорці, що
   змінюють набір ref-ів, — закрито. Невідомий прапорець — закрито (fail-closed).
7. **Windows**: порівняння шляхів через `Path.GetFullPath` + `StringComparison.OrdinalIgnoreCase` на
   Windows/macOS; лексер знає роздільники PowerShell і `cmd /c`; `pre-push` з `\n`; `File.SetUnixFileMode`
   лише за `!OperatingSystem.IsWindows()`; тести, що залежать від `sh`, на Windows — `Assert.Inconclusive`.

## Ризики й межі з паралельними спеками

- 005 розширює `ToonWriter` і `NextHints`: 006 їх лише читає/не змінює; власні тексти — у `GateReasons`.
- 003 може додати `daemon.json` у `.arv/`: блок `.gitignore` з 006 його вже ігнорує.
- `docs/plan.md` §2/§4.3/§9 змінено в 006 (погоджено власником): можливий конфлікт злиття з 003/005 у
  тих самих рядках §9 — розв'язується тривіально.
- Жива перевірка — лише в тимчасовому репозиторії поза цим worktree (інакше хук гейтить самого
  оркестратора, бо Claude Code підхоплює налаштування одразу).

## Complexity Tracking

Немає.
