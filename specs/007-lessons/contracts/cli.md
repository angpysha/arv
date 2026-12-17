# Contract: `arv lesson` і зміни `show`/`wait` (007)

Доповнює [005 contracts/cli.md](../../005-agent-cli/contracts/cli.md). Загальні правила ті самі:
TOON типово поза терміналом, людський текст у терміналі, `--format toon|json` примусово (глобальна
опція перед іменем команди); TOON-енкодер 005 без кінцевого `\n`, команда дописує один `\n` (рядки беруться в лапки лише там, де цього вимагає TOON, напр. через `,`); JSON — один
об'єкт в один рядок; помилка — `arv: <текст>\n` у stderr, stdout порожній, код 1.

## Коди виходу

| Команда | 0 | 1 |
|---|---|---|
| `arv lesson propose` | пропозицію записано | помилка аргументів, ядра або бази; у базі без змін |
| `arv lesson list` | перелік надруковано (зокрема порожній чи з пропущеними файлами) | помилка виконання |

Кодів 2 і 3 команди не мають. `show`/`wait` — коди без змін (005).

## `arv lesson propose`

```text
arv lesson propose <thread-id> --title <title> -m <text>
arv lesson propose <thread-id> --repeats <lesson-id>
```

| Опція | Значення |
|---|---|
| `<thread-id>` | `t<n>`, обов'язковий |
| `--title` | назва уроку: один рядок, 1…120 символів після обрізання |
| `-m`, `--message` | текст уроку: 1…4 000 символів, багаторядковий |
| `--repeats` | id наявного уроку (`arv lesson list`) |

Автор пропозиції — `agent`; раунд — останній раунд рев'ю на момент запису.

### stdout, TOON

```text
thread: t3
review: r_12
kind: new
status: pending
waiting: 1
next: Propose the remaining lessons with arv lesson propose <thread> --title <title> -m <text>.
```

- `kind` — `new` або `repeat`; для `repeat` після `kind` іде `repeats: <lesson-id>`.
- `status` — завжди `pending`.
- `waiting` — скільки тредів рев'ю ще чекають пропозиції після операції.
- `next`: `waiting > 0` → текст вище; `waiting = 0` →
  `The human approves lessons in the UI. Continue with the review.`

### JSON

```json
{"thread":"t3","review":"r_12","kind":"repeat","repeats":"compare-strings-ordinally","status":"pending","waiting":0,"next":"The human approves lessons in the UI. Continue with the review."}
```

Ключа `repeats` немає для `new`.

### Людський текст

```text
Proposed a lesson for t3 of r_12; waiting for the human. 1 marked thread still needs a proposal.
Next: Propose the remaining lessons with arv lesson propose <thread> --title <title> -m <text>.
```

Для повтору: `Proposed t3 of r_12 as a repeat of compare-strings-ordinally; waiting for the human.`;
для нуля — `No marked threads need a proposal.`

### Помилки (stderr, код 1)

| Ситуація | stderr |
|---|---|
| немає підкоманди | `arv: missing subcommand. Run 'arv lesson --help'.` |
| невідома підкоманда | `arv: unknown subcommand '<x>' for 'lesson'. Run 'arv lesson --help'.` |
| немає id треда | `arv: missing thread id. Run 'arv lesson propose --help'.` |
| неправильний id треда | `arv: invalid thread id '<x>' (expected t<number>).` |
| зайвий позиційний аргумент | `arv: unexpected argument '<x>' for 'lesson propose'. Run 'arv lesson propose --help'.` |
| ні `--title`/`-m`, ні `--repeats` | `arv: give --title and -m for a new lesson, or --repeats <lesson-id>.` |
| `--repeats` разом з `--title` або `-m` | `arv: --repeats cannot be combined with --title or -m.` |
| є `--title` без `-m` або навпаки | `arv: a new lesson needs both --title and -m.` |
| `-m` і `--message` разом | `arv: option '--message' specified more than once.` |
| порожня або багаторядкова назва, задовга | `arv: lesson title must be one line of 1 to 120 characters.` |
| порожній або задовгий текст | `arv: lesson text must have 1 to 4000 characters.` |
| неправильний id уроку | `arv: invalid lesson id '<x>' (expected lowercase letters, digits and '-').` |
| тред не існує | `arv: thread t9 not found.` |
| рев'ю закрите | текст `Conflict` ядра про закрите рев'ю (як `reply`) |
| тред не позначено | `arv: thread t3 is not marked as a lesson. The human marks lessons in the UI.` |
| урок треда вже затверджено | `arv: the lesson of thread t3 is already approved as <lesson-id>.` |
| урок для повтору не знайдено | `arv: lesson '<x>' not found. Run 'arv lesson list'.` |
| урок для повтору пошкоджений | `arv: lesson file .arv/lessons/<x>.md cannot be read: <причина>.` |

Перевірки аргументів, id і текстів — до першого звернення до бази (не створюють `.arv/`).

## `arv lesson list`

```text
arv lesson list
```

Читає `.arv/lessons/`; базу не відкриває й теку не створює.

### TOON

```text
lessons[2]{id,count,title,file}:
  compare-strings-ordinally,2,Compare strings ordinally,.arv/lessons/compare-strings-ordinally.md
  lesson-3fa1c2d4,1,Не змінюй робоче дерево,.arv/lessons/lesson-3fa1c2d4.md
next: "When a marked thread repeats a lesson, run arv lesson propose <thread> --repeats <id>."
```

- Порядок: `count` спадно, потім `id` ординально. `file` — відносно кореня worktree, з `/`.
- Порожній перелік: `lessons: []`.
- Пропущені файли: поле `skipped[N]: <path>,<path>` після `lessons`, лише коли непорожнє.

### JSON

```json
{"lessons":[{"id":"compare-strings-ordinally","count":2,"title":"Compare strings ordinally","file":".arv/lessons/compare-strings-ordinally.md"}],"next":"…"}
```

Ключ `skipped` (масив рядків) — лише коли непорожній.

### Людський текст

```text
2 lessons:
   2  compare-strings-ordinally  Compare strings ordinally
   1  lesson-3fa1c2d4            Не змінюй робоче дерево
Skipped (cannot read): .arv/lessons/broken.md
Next: When a marked thread repeats a lesson, run arv lesson propose <thread> --repeats <id>.
```

Порожньо: `No lessons yet.`

## `arv lesson --help`, `arv lesson propose --help`, `arv lesson list --help`

Друкують usage у stdout, код 0, без звернення до бази.

## Зміни `show` і `wait`

Поле `lessons` — треди, що чекають пропозиції (data-model «Похідні стани треда»), за id треда. Лише коли
список непорожній; інакше вивід побайтово як у 005.

### TOON

```text
review: r_12
round: 2
verdict: approved
summary: Handle token refresh
threads: []
lessons[1]{thread,file,lines,note,body}:
  t3,src/Auth/TokenService.cs,41-48,"","Compare strings ordinally, not with the current culture."
next: "Approved. Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then commit without changing files."
```

- `lines` — як у `threads` (число для одного рядка, `N-M` інакше).
- `note` — примітка останньої відхиленої пропозиції треда, інакше порожній рядок.
- `body` — перший коментар треда.

### JSON

Ключ `lessons` — масив об'єктів `{"thread","file","lines","note","body"}` (`lines` — рядок, `note` —
рядок або `null`) після `threads`; ключа немає, коли список порожній.

### Людський текст

Після блоку тредів: `Lessons to propose (1):` і рядки `  t3 src/Auth/TokenService.cs:41-48  <перший
рядок тіла>`; для відхиленої — ще `      rejected: <перший рядок примітки>`.

### `next`

| Стан | Без уроків (005, без змін) | З уроками |
|---|---|---|
| `approved` | `Approved. Commit without changing files.` | `Approved. Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then commit without changing files.` |
| `pending` | `Run arv wait r_<n> to block until the human verdict.` | `Propose each lesson with arv lesson propose <thread> --title <title> -m <text>, then run arv wait r_<n>.` |
| `changes_requested` (усі три варіанти) | без змін | без змін |
| `closed` | без змін | уроків немає (закрите рев'ю не просить пропозицій) |
| `wait` таймаут | `No verdict yet. Run arv wait r_<n> again.` | без змін |

Пропозиції й файли уроків не змінюють дерева знімка, тож `Approved … then commit` лишається правдою:
файли `.arv/lessons/` можна комітити разом з апрувленим станом.
