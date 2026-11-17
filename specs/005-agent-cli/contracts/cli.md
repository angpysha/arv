# Contract: `arv wait`, `arv reply` і зміни `show`/`submit` (005)

Доповнює [001 contracts/cli.md](../../001-foundation/contracts/cli.md) (глобальні опції, помилки)
і [002 contracts/cli.md](../../002-review-core/contracts/cli.md) (`submit`, `show`). Рішення
OQ-1…OQ-7 — у [spec.md](../spec.md#clarifications).

Загальні правила (як у 002):

- Формат: TOON, коли stdout не термінал і `--format` не задано; людський текст, коли stdout —
  термінал; `--format toon|json` примусово. `--format` — глобальна опція перед іменем команди.
- TOON-документ пише енкодер ([toon-api.md](toon-api.md)) без кінцевого переносу рядка, а команда
  дописує один `\n` (OQ-2). Кінці рядків завжди LF, на всіх ОС.
- JSON: один об'єкт в один рядок, `\n` у кінці, UTF-8 без BOM, не-ASCII як є (`JsonOutput` з 002).
- Помилка (код 1): stderr `arv: <текст>\n`, stdout порожній.

## Коди виходу (§4.3)

| Код | `wait` | `reply` | `show` (без змін з 002) |
|---|---|---|---|
| 0 | вердикт `approved`; закрите рев'ю з `approved` чи `pending` | успіх | `approved`, `pending` |
| 1 | помилка | помилка | помилка |
| 2 | вердикт `changes_requested` (зокрема в закритого рев'ю) | — | `changes_requested` |
| 3 | таймаут без вердикту | — | — |

## Поле `note` у `show` і `wait` (OQ-7, §4.3)

`note` — примітка до вердикту останнього раунду. Вона стоїть одразу після `verdict` і є лише тоді,
коли примітка непорожня. У JSON поля немає, якщо примітки немає. У людському тексті друкується
другим рядком `Note: <перший рядок примітки>`.

```text
review: r_12
round: 2
verdict: changes_requested
note: "Split the service, it does too much"
summary: Handle token refresh
threads: []
next: "Address the verdict note, then run arv submit -m <summary>."
```

## `next` (остаточні тексти, OQ-6)

| Команда і стан | `next` |
|---|---|
| `show`/`wait`: рев'ю `closed` | `Review is closed. Run arv submit to start a new review.` |
| `show`/`wait`: `approved` | `Approved. Commit without changing files.` |
| `show`/`wait`: `changes_requested`, є відкриті треди | `Fix each open thread, answer it with arv reply <thread> -m <text> --fixed, then run arv submit -m <summary>.` |
| `show`/`wait`: `changes_requested`, відкритих тредів немає, є примітка | `Address the verdict note, then run arv submit -m <summary>.` |
| `show`/`wait`: `changes_requested`, ні тредів, ні примітки | `Make the requested changes, then run arv submit -m <summary>.` |
| `show`: `pending`; `submit`: новий раунд | `Run arv wait r_<n> to block until the human verdict.` |
| `wait`: таймаут | `No verdict yet. Run arv wait r_<n> again.` |
| `submit`: без змін | `No changes since round <n>. Edit files before submitting again.` (без змін) |
| `reply`: лишились відкриті треди | `Reply to the remaining open threads, then run arv submit -m <summary>.` |
| `reply`: відкритих тредів немає | `Run arv submit -m <summary> to submit the fixes.` |

Пріоритет у `show`/`wait`: `closed` → вердикт. Рядок «ні тредів, ні примітки» не входив у таблицю
OQ-6; його додано під час реалізації і погоджено власником 2026-11-17 (текст «Address the verdict
note» без примітки вводив би агента в оману).

## `arv wait`

```text
arv wait [<review-id>] [--timeout <seconds>]
arv wait [<review-id>] [--timeout=<seconds>]
```

| Опція | Значення |
|---|---|
| `<review-id>` | `r_<n>`; без нього — рев'ю поточної гілки, як у `show` |
| `--timeout` | ціле від `0` до `86400`; типово `90`; `0` — одна перевірка без очікування |

Поведінка:

1. Рев'ю визначається один раз на старті (як `show`); далі `wait` стежить саме за ним.
2. Якщо рев'ю закрите або вердикт останнього раунду не `pending`, `wait` друкує стан і завершується
   одразу.
3. Інакше кожні 250 мс перевіряє лічильник змін бази й перечитує стан, коли той змінився. Новий
   раунд (знову `pending`) — чекати далі.
4. Коли минає таймаут, `wait` ще раз перечитує стан. Якщо вердикт з'явився — як у п. 2, інакше код 3.

stdout у випадках п. 2 побайтово дорівнює `arv show <id>` для того самого стану і формату. При
таймауті stdout — та сама форма з вердиктом `pending`, але `next` = `No verdict yet. Run arv wait
r_<n> again.` Наприклад:

```text
review: r_12
round: 3
verdict: pending
summary: Address review comments
threads[1]{id,type,file,lines,status,body}:
  t5,nit,src/Api/Program.cs,12,open,Rename var
next: No verdict yet. Run arv wait r_12 again.
```

У людському форматі `wait` перед очікуванням пише в stderr один рядок
`Waiting for a verdict on r_12 (up to 90 s)...` (для `--timeout 0` не пише). У TOON/JSON stderr
порожній.

Помилки (stderr, код 1, stdout порожній):

| Ситуація | stderr |
|---|---|
| рев'ю гілки немає / від'єднаний HEAD / неправильний чи неіснуючий id | ті самі тексти, що в `show` (002) |
| `--timeout` не число, від'ємне, > 86400 | `arv: invalid --timeout '<x>' (expected whole seconds from 0 to 86400).` |
| `--timeout` без значення | `arv: option '--timeout' requires a value.` (001 `ArgReader`) |
| зайвий позиційний аргумент | `arv: unexpected argument '<x>' for 'wait'. Run 'arv wait --help'.` |
| інша помилка бази | `arv: <текст>` |

Тимчасове блокування бази записом (`SQLITE_BUSY`/`SQLITE_LOCKED`) не є помилкою: перевірка
повторюється в наступному циклі. Перерваний процес (Ctrl+C, сигнал) нічого не друкує в stdout.

## `arv reply`

```text
arv reply <thread-id> -m <text> [--fixed]
arv reply <thread-id> --message=<text> [--fixed]
```

| Опція | Значення |
|---|---|
| `<thread-id>` | `t<n>` (обов'язковий) |
| `-m`, `--message` | текст відповіді, непорожній після обрізання пробілів; зберігається як є |
| `--fixed` | разом з коментарем перевести тред у `resolved` (одна транзакція) |

Коментар має автора `agent` і прив'язаний до останнього раунду рев'ю (FR-028 з 002). Відповідь без
`--fixed` статус треда не змінює (і `resolved` тред не перевідкриває).

### stdout, TOON

```text
thread: t3
review: r_12
status: resolved
open: 1
next: "Reply to the remaining open threads, then run arv submit -m <summary>."
```

- `status` — статус треда після операції.
- `open` — кількість відкритих тредів рев'ю після операції.

### stdout, JSON

```json
{"thread":"t3","review":"r_12","status":"resolved","open":1,"next":"Reply to the remaining open threads, then run arv submit -m <summary>."}
```

### stdout, людський текст

```text
Replied in t3 of r_12; thread resolved. 1 open thread left.
Next: Reply to the remaining open threads, then run arv submit -m <summary>.
```

Без `--fixed`: `Replied in t3 of r_12. 2 open threads left.`; для нуля — `No open threads left.`

### Помилки (код 1, у базі без змін)

| Ситуація | stderr |
|---|---|
| немає id треда | `arv: missing thread id. Run 'arv reply --help'.` |
| неправильний id (`3`, `t_3`, `r_3`, `t0`) | `arv: invalid thread id '<x>' (expected t<number>).` |
| немає `-m` | `arv: option '--message' is required.` |
| і `-m`, і `--message` | `arv: option '--message' specified more than once.` |
| порожній або пробільний текст | `arv: reply text must not be empty.` |
| тред не існує | `arv: thread t9 not found.` (ядро, `NotFound`) |
| рев'ю закрите | текст `Conflict` ядра 002 про закрите рев'ю |
| зайвий позиційний аргумент | `arv: unexpected argument '<x>' for 'reply'. Run 'arv reply --help'.` |

Перевірки аргументів, id і тексту йдуть до першого звернення до бази (не створюють `.arv/`).

## Зміни `submit` і `show` відносно 002

- `next` для `pending` і `changes_requested` — за таблицею вище (OQ-6). Решта виводу без змін.
- `show`: поле `note` (OQ-7).
- Енкодер 005 дає для `submit`/`show` той самий текст, що мінімальний записувач 002, зокрема
  `threads: []` і кінцевий `\n`.
