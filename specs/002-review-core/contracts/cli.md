# Contract: `arv submit` і `arv show` (002)

Доповнює [001 contracts/cli.md](../../001-foundation/contracts/cli.md) (глобальні опції, помилки,
stderr) і `docs/plan.md` §4.3. Відповідно до рішення OQ-2 загальний TOON-енкодер і остаточні тексти
`next` належать 005; `--format json` для цих двох команд є вже в 002 (OQ-7). 005 може замінити записувач, але форма полів і коди виходу
нижче — це контракт.

Формат: TOON, коли stdout не термінал і `--format` не задано. Людський текст, коли stdout
термінал. `--format toon` примусово вмикає TOON. `--format json` друкує ті самі поля одним
JSON-об'єктом (див. «JSON» нижче). Правила TOON описані в research R-TOON-1. Кожен
рядок закінчується `\n`.

## `arv submit`

```text
arv submit -m <summary> [--target <branch>]
arv submit --message=<summary> [--target=<branch>]
```

| Опція | Обов'язкова | Значення |
|---|---|---|
| `-m`, `--message` | так | резюме раунду, непорожнє після обрізання пробілів |
| `--target` | ні | ім'я цільової гілки; типово — ціль наявного рев'ю або `main` |
| `--paths` | — | не підтримується (OQ-3, перенесено в 009) |

`ArgReader` з 001 розбирає `-m <значення>` як окрему опцію. Команда сама зводить `-m` і
`--message` в одне значення. Якщо задано обидві, це помилка `arv: option '--message' specified more
than once.` з кодом 1. Форми `-m=<x>` немає.

### stdout, TOON

Новий раунд:

```text
review: r_12
round: 2
files: 3
next: "Wait for the human verdict, then run arv show r_12."
```

Без змін (FR-012):

```text
review: r_12
round: 2
files: 3
unchanged: true
next: No changes since round 2. Edit files before submitting again.
```

- `files` — кількість файлів у diff раунду від бази (після фільтра `.arv/`).
- Поле `unchanged` присутнє лише тоді, коли воно `true`.
- `next` — як у таблиці нижче. Значення беруться в лапки за правилами TOON (R-TOON-1). Кома
  будь-де, зокрема в полі `key: value`, вимагає лапок. Тому в першому прикладі лапки є, а в
  другому їх немає.

### stdout, людський текст

```text
Submitted r_12 round 2: 3 files changed against main.
Next: Wait for the human verdict, then run arv show r_12.
```

Без змін: `No changes since round 2 of r_12.` і далі рядок `Next: …`. Для одного файлу пишеться
`1 file changed`.

### Коди і помилки

| Ситуація | stderr | Код |
|---|---|---|
| успіх, зокрема «без змін» | — | 0 |
| немає `-m` або воно порожнє | `arv: option '--message' is required.` / `arv: summary must not be empty.` | 1 |
| `--paths` | `arv: --paths is not supported yet; path filters arrive with artifact review.` | 1 |
| немає комітів | `arv: repository has no commits; create an initial commit first.` | 1 |
| від'єднаний HEAD | `arv: HEAD is detached; switch to a branch first.` | 1 |
| ціль не знайдена | `arv: target branch '<t>' not found (looked for refs/heads/<t> and refs/remotes/origin/<t>); pass --target.` | 1 |
| немає спільного предка | `arv: branch '<b>' has no common ancestor with '<t>'.` | 1 |
| `--target` ≠ ціль рев'ю | `arv: review r_12 targets '<t1>'; close it to change the target to '<t2>'.` | 1 |
| знімок не вдався (наприклад, вкладений репозиторій без коміту) | `arv: cannot snapshot the work tree: <перший рядок помилки git>` | 1 |
| зайвий позиційний аргумент | `arv: unexpected argument '<x>' for 'submit'. Run 'arv submit --help'.` | 1 |
| рев'ю гілки змінювалося під час `submit` (3 спроби) | `arv: cannot submit: the review of this branch kept changing during submit; try again.` | 1 |
| запис ref-а не вдався (ref зайнятий не сиротою, збій git) | `arv: cannot write snapshot ref '<ref>': <перший рядок помилки git>` | 1 |

### stdout, JSON

```json
{"review":"r_12","round":2,"files":3,"unchanged":false,"next":"Wait for the human verdict, then run arv show r_12."}
```

У JSON поле `unchanged` присутнє завжди.

## `arv show`

```text
arv show [<review-id>]
```

- Без аргументу показується рев'ю поточної гілки: `open` або `approved`, а якщо таких немає —
  останнє за id.
- З `r_<n>` показується саме це рев'ю.

### stdout, TOON (форма §4.3)

```text
review: r_12
round: 2
verdict: changes_requested
summary: Handle token refresh
threads[2]{id,type,file,lines,status,body}:
  t3,blocking,src/Auth/TokenService.cs,41-48,open,"Null check missing, see line 41"
  t5,nit,src/Api/Program.cs,12,open,Rename var
next: "Fix the open threads, then run arv submit -m <summary>."
```

- `round` — номер останнього раунду; `verdict` і `summary` теж беруться з нього.
- `threads` містить лише треди зі статусом `open` з усіх раундів, упорядковані за id. `lines`
  записується як `N`, якщо `line_start = line_end`, інакше як `N-M`. `body` — тіло першого
  коментаря треда.
- Без відкритих тредів: `threads: []`.

### stdout, людський текст

```text
r_12 round 2: changes_requested
Summary: Handle token refresh
Open threads (2):
  t3 blocking src/Auth/TokenService.cs:41-48  Null check missing, see line 41
  t5 nit      src/Api/Program.cs:12  Rename var
Next: Fix the open threads, then run arv submit -m <summary>.
```

У людському тексті `body` показується лише першим рядком. Без відкритих тредів друкується `Open threads: none`.

### stdout, JSON

```json
{"review":"r_12","round":2,"verdict":"changes_requested","summary":"Handle token refresh","threads":[{"id":"t3","type":"blocking","file":"src/Auth/TokenService.cs","lines":"41-48","status":"open","body":"Null check missing, see line 41"},{"id":"t5","type":"nit","file":"src/Api/Program.cs","lines":"12","status":"open","body":"Rename var"}],"next":"Fix the open threads, then run arv submit -m <summary>."}
```

## JSON (обидві команди)

- Один об'єкт в один рядок, `\n` у кінці, UTF-8 без BOM. Ключі ті самі, що в TOON, порядок як у
  прикладах.
- `threads` — масив об'єктів (порожній — `[]`); `lines` завжди рядок (`"12"`, `"41-48"`).
- Рядки екрануються стандартно для JSON; не-ASCII символи (кирилиця, емодзі) пишуться як є, без
  `\uXXXX` (`JavaScriptEncoder.UnsafeRelaxedJsonEscaping`).
- Помилки й коди виходу ті самі, що для TOON: помилка йде в stderr текстом, stdout порожній.

### `next` (попередні тексти; остаточні — у 005)

> (005) Остаточні тексти `next` (зокрема нові для `pending` і `changes_requested`) і поле `note` у
> `show` — у [005 contracts/cli.md](../../005-agent-cli/contracts/cli.md). Таблиця нижче — історія 002.

| Стан | `next` |
|---|---|
| статус `closed` | `Review is closed. Run arv submit to start a new review.` |
| вердикт `approved` | `Approved. Commit without changing files.` |
| вердикт `changes_requested` | `Fix the open threads, then run arv submit -m <summary>.` |
| вердикт `pending` | `Wait for the human verdict, then run arv show r_<n>.` |
| `submit` без змін | `No changes since round <n>. Edit files before submitting again.` |

### Коди і помилки

| Ситуація | stderr | Код |
|---|---|---|
| вердикт останнього раунду `approved` або `pending` | — | 0 |
| вердикт `changes_requested` | — | 2 |
| рев'ю для поточної гілки немає | `arv: no review for branch '<b>'. Run arv submit -m <summary>.` | 1 |
| від'єднаний HEAD без id | `arv: HEAD is detached; pass a review id.` | 1 |
| неправильний id | `arv: invalid review id '<x>' (expected r_<number>).` | 1 |
| рев'ю не існує | `arv: review r_99 not found.` | 1 |
| зайвий позиційний аргумент | `arv: unexpected argument '<x>' for 'show'. Run 'arv show --help'.` | 1 |

Код виходу для закритого рев'ю визначає вердикт останнього раунду. Вердикт `pending` у закритого
рев'ю дає 0.
