# Research: Gate and Init (006)

Дослідження 2026-11-17: три субагенти (документація й локальні інсталяції) плюс власні експерименти на
git 2.49. Рішення власника — у [spec.md](spec.md#clarifications). Тут — технічні рішення, що з них
випливають.

## R-HOOK-1. Claude Code (2.1.207 локально; code.claude.com/docs/en/hooks)

- Конфіг: `.claude/settings.json` → `hooks.PreToolUse[] = {matcher, hooks:[{type:"command", command,
  timeout}]}`. Хуки з усіх файлів налаштувань виконуються; проєктні хуки працюють і в недовіреній теці.
  Зміни файлів підхоплюються без перезапуску.
- stdin: `{session_id, transcript_path, cwd, permission_mode, hook_event_name, tool_name, tool_input,
  tool_use_id}`; для `Bash` — `tool_input.command`. Субагенти теж викликають хук (`agent_id`).
- Блокують лише код 2 (stderr іде моделі) і JSON `hookSpecificOutput.permissionDecision:"deny"` при
  коді 0. Інший ненульовий код, таймаут, `arv` не знайдено — **виклик проходить**. Тому fail-closed
  реалізується в самому `arv` (R-OUT-1), а в конфігу Claude — нейтральна до оболонки команда.
- Виконання: `sh -c` (Git Bash на Windows; без Git Bash — інструмент `PowerShell` замість `Bash`).
- Matcher: `Bash|PowerShell|Monitor|Edit|Write|MultiEdit|NotebookEdit` (оболонки + редагування для
  захисту, FR-024).
- Обходи (залишкові ризики): `disableAllHooks`, `--bare`, `--settings`, `--setting-sources`.

**Decision**: `{"matcher": "<вище>", "hooks": [{"type": "command", "command": "arv gate --hook",
"timeout": 30}]}`. Без `sh`-обгорток, бо Copilot теж читає цей файл і запускає `command` через
`bash`/`pwsh` (R-HOOK-2).

## R-HOOK-2. Copilot CLI (1.0.34 локально; docs ≈1.0.113)

- Читає `.github/hooks/**/*.json` (рекурсивно), а також `hooks` з `.claude/settings*.json` і
  `.github/copilot/settings*.json`; користувацькі — `~/.copilot/hooks`. Репо-хуки — лише в довіреній
  теці (або з `--allow-all-tools`). Хуки читаються на старті сесії.
- Схема 1.0.34 (zod, невалідний елемент відкидає весь файл): `{version?:1, disableAllHooks?, hooks:{
  <event>:[{type:"command", bash?, powershell?, command?, cwd?, env?, timeoutSec?}]}}`. Ключ
  `PreToolUse` (PascalCase) вмикає Claude-сумісний payload: `{hook_event_name, session_id, timestamp,
  cwd, tool_name, tool_input}`; `camelCase` `preToolUse` — `{sessionId, timestamp, cwd, toolName,
  toolArgs}` (`toolArgs` — JSON-рядок). `matcher` ігнорується: хук іде на кожен інструмент.
- Інструменти оболонки: `bash` (macOS/Linux), `powershell` (Windows), `command`; `write_bash`/
  `write_powershell` — поле `input` (ввід в асинхронну оболонку).
- Виконання: `bash --norc --noprofile -c`, на Windows `pwsh -nop -nol -c` (PowerShell 7).
- Відмова в 1.0.34 — лише JSON `{"permissionDecision":"deny","permissionDecisionReason":…}` у stdout;
  код 2 з порожнім stdout, інший код, крах, таймаут — **пропуск**. У ≈1.0.113: код 2 або будь-який
  ненульовий — відмова; таймаут — пропуск. `"allow"` знімає запит дозволу — `arv` його не друкує.
- Власник (OQ-9 C) оновлює Copilot перед живою перевіркою; контракт R-OUT-1 відмовляє на обох версіях.

**Decision**: `.github/hooks/arv.json`:
`{"version":1,"hooks":{"PreToolUse":[{"type":"command","bash":…,"powershell":…,"timeoutSec":30}]}}`.
`bash` і `powershell` спершу перевіряють наявність `arv` і без нього друкують JSON-відмову з кодом 2;
`powershell` закінчується `; exit $LASTEXITCODE` (інакше `-c` зводить код до 0/1). Жива перевірка на
1.0.114 (2026-11-23): за коду 2 агент бачить лише `hook exited with code 2`, тому Copilot-хук перетворює
код 2 від `arv` на 0 (JSON-відмова в stdout дає причину); репо-хуки вантажаться лише в довіреній теці
(`--allow-all-tools` більше її не довіряє; `COPILOT_ALLOW_ALL=true` або `trustedFolders`). Точний текст —
[contracts/hook-files.md](contracts/hook-files.md).

## R-HOOK-3. VS Code Copilot (1.144 / Copilot 0.72 локально)

- Local harness (до 02.2027): `chat.hookFilesLocations` типово включає `.github/hooks`; Claude-файли —
  лише з `chat.useClaudeHooks`. Ключі PascalCase/camelCase; поля `command`, `bash`, `powershell`,
  `windows`/`linux`/`osx`, `timeoutSec`. macOS — `/bin/sh`, Windows — PowerShell 5.1.
- stdin snake_case; термінал — `run_in_terminal` з `tool_input.command`. Відмова — код 2 (stderr) або
  `hookSpecificOutput.permissionDecision`.
- Copilot harness — та сама поведінка, що CLI.

**Decision**: той самий `.github/hooks/arv.json`; рядки `bash`/`powershell` сумісні з `sh` і PS 5.1.
Жива перевірка VS Code не входить у критерій готовності; лишається необов'язковою.

## R-OUT-1. Контракт виводу хука (OQ-6 A)

Відмова: stdout — рівно один рядок JSON без BOM:
`{"permissionDecision":"deny","permissionDecisionReason":R,"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"deny","permissionDecisionReason":R}}`,
stderr — `arv gate: R`, код 2. Пропуск: stdout порожній, код 0. Помилка будь-де в `--hook` → відмова
з `R = "the arv gate failed: <msg>. Next: …"`. Працює в Claude Code (код 2 + stderr), Copilot 1.0.34
(JSON), Copilot новий (код 2), VS Code (код 2 / `hookSpecificOutput`).

## R-TREE-1. Порівняння дерев (OQ-2 A, OQ-3 A)

Експерименти (git 2.49):

- Застейджено `EVIL`, у робочому дереві `APPROVED`: знімок (копія індексу + `add -A`) дорівнює
  апрувленому, а `git commit` комітить `EVIL`. Правило «лише знімок» небезпечне.
- `git write-tree` на справжньому індексі змінює `.git/index` (cache-tree). На копії
  (`GIT_INDEX_FILE`) справжній індекс не змінюється.
- `.arv/.gitignore` (`arv.db`, `arv.db-wal`, `arv.db-shm`) не ігнорує сам себе → `git add -A` додає його;
  знімок відкидає `.arv/`, коміт — ні.

**Decision**:

- `TreeNormalizer.WithoutArv(tree)`: якщо `ls-tree <tree> .arv` порожній — дерево як є (без тимчасового
  індексу); інакше тимчасовий індекс: `read-tree <tree>`, `rm --cached -r -q --ignore-unmatch .arv`,
  `write-tree`.
- `PredictCommitTree(adds, all)`: `TempIndex.Create` (копія), для кожного відтворюваного `git add …` —
  `git add <ті самі аргументи>` з `GIT_INDEX_FILE`; для `-a` — `git add -u`; `write-tree`; далі
  `WithoutArv`. Відтворення йде з каталогу, з якого його запускає команда (cwd після `cd`), бо шляхи
  в `git add` відносні.
- Commit відкритий ⇔ `WithoutArv(predicted) == approved` і `ComputeTree() == approved`.
- Push/PR: `WithoutArv(HEAD^{tree}) == approved`; `pre-push`: `WithoutArv(<sha>^{tree}) == approved`.
- Відтворювані `git add`: будь-які аргументи, крім `-p`/`--patch`/`-i`/`--interactive`/`-e`/`--edit`
  (закрито) і `-n`/`--dry-run` (ігнорується).

**Alternatives**: git `pre-commit` з точним індексом (OQ-2 C, відхилено); `push --porcelain --dry-run`
(OQ-3 C, відхилено — мережа).

## R-PUSH-1. `pre-push` (перевірено)

- stdin: `<local ref> <local sha> <remote ref> <remote sha>`; `HEAD:main` дає `HEAD` як local ref;
  видалення — `(delete) 0000…`; кілька ref-ів — кілька рядків; хук викликається й для `--dry-run`.
- cwd — корінь робочого дерева; у linked worktree git експортує `GIT_DIR=<common>/worktrees/<n>`;
  тека хуків — спільна (`core.hooksPath` або `<common>/hooks`).
- `--no-verify`, `-c core.hooksPath=/dev/null` обходять хук (документується).

**Decision**: див. FR-032. Ref без нових комітів: `git rev-list -n 1 <sha> --not --remotes=<remote>`
порожній. Гілка: `refs/heads/X` → X; `HEAD` → поточна гілка; інше (теги, sha) з новими комітами →
гілка, чий кінчик дорівнює sha (`for-each-ref --points-at`), інакше закрито.

## R-LEX-1. Розпізнавання команд (OQ-1 A)

Власний лексер (BCL, без `Regex`): POSIX-подібні лапки, `\`, бектик PowerShell поза одинарними лапками,
роздільники `; && || | & \n ( )`, `\r` як пробіл. Повертає прості команди (масив слів) і ознаку
`Unresolvable` з причиною (`$(`, бектик-підстановка в sh, `eval`, змінна як програма/підкоманда,
незакрита лапка, `<<` heredoc в оболонку, `GIT_DIR`/`GIT_WORK_TREE`/`--git-dir`/`--work-tree`).
Аналізатор: префікси, рекурсія в `-c`/`-Command`/`/c`, базове ім'я програми без регістру й
`.exe/.cmd/.bat`, глобальні опції git, точна підкоманда, аліаси, розгортання коротких прапорців.

Fail-closed за FR-020: нерозбірне + в нормалізованому тексті (нижній регістр) є `git`/`gh`/`hub` і
`commit`/`push`/`pr` → відмова; інакше пропуск. Аліаси: `-c alias.X=…` у команді, далі
`git config --get-regexp ^alias\.` цільового репо, лише коли підкоманда не з переліку відомих
вбудованих (швидкий шлях без git).

**Alternatives**: `Regex` за сирим текстом (хибні пропуски/блокування); повний парсер bash/PowerShell
(надмірно для MVP).

## R-SCOPE-1. Репозиторій проєкту (OQ-5 A)

Каталог проєкту: `CLAUDE_PROJECT_DIR`, інакше `COPILOT_PROJECT_DIR`, інакше `cwd` хука. Спільний
git-каталог: `git rev-parse --path-format=absolute --git-common-dir`. Порівняння шляхів — після
`Path.GetFullPath`, без урахування регістру на Windows і macOS (файлові системи типово нечутливі),
ординально на Linux. Якщо каталог проєкту не в git — строгий гейт не діє (нема чого гейтити).

## R-INIT-1. Злиття конфігурацій

- JSON: `System.Text.Json.Nodes.JsonNode.Parse` (з коментарями й кінцевими комами — `JsonDocumentOptions`)
  і запис через `Utf8JsonWriter` з відступом 2 пробіли (без рефлексії; перевіряється AOT-публікацією).
  Наш запис ідентифікується за командою, що містить `arv gate --hook`; наявний замінюється на
  канонічний, відсутній — додається в кінець масиву `PreToolUse`.
- Кінці рядків: якщо наявний файл містить `\r\n` — пишемо `\r\n`; новий файл — `\n` (git сам
  конвертує за `core.autocrlf`).
- Якщо після злиття вміст байтово не змінився — файл не переписується (`unchanged`).
- `AGENTS.md`, `.gitignore`: блоки між маркерами (`<!-- arv:begin -->`…`<!-- arv:end -->`,
  `# arv:begin`…`# arv:end`); замінюється лише вміст блоку.
- `pre-push`: маркер `# arv:pre-push` у файлі; без маркера — чужий (код 1). На Unix — `chmod 755`
  через `File.SetUnixFileMode` (не на Windows).
- `arv` у `PATH`: пошук файлу `arv` (Windows — `arv.exe`/`PATHEXT`) у теках `PATH`.

## R-PERF-1

AOT-старт ≈ 10 мс; швидкий шлях хука — розбір JSON і лексер без git (SC-004 ≤ 50 мс). Рішення для
commit — кілька викликів git (`rev-parse`, `add`, `write-tree`, `ComputeTree`) і відкриття бази.

## R-DEP-1

Нових залежностей немає. `System.Text.Json` (вже в спільному фреймворку) — `JsonDocument`/`JsonNode`/
`Utf8JsonWriter`, AOT-safe без серіалізатора.
