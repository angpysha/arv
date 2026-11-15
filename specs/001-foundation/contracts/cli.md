# Contract: CLI surface у спеці 001

Повний перелік команд і кодів виходу — `docs/plan.md`, розділ 4.3. Тут лише те, що 001 реалізує
і що спільне для всіх команд.

## Синтаксис

```text
arv [глобальні опції] <команда> [аргументи команди]
arv --version
arv --help | -h
arv
```

## Глобальні опції

| Опція | Значення | Поведінка в 001 |
|---|---|---|
| `--version` | — | друкує `arv <версія>` у stdout, код 0; решта аргументів ігнорується |
| `--help`, `-h` | — | друкує довідку в stdout, код 0 |
| `--format <toon\|json>` | типово: `toon`, якщо stdout не термінал; інакше людський текст | розбирається і передається команді; у 001 жодна команда його не використовує |
| `--debug` | — | у разі помилки друкує в stderr повний стек; також вмикається змінною `ARV_DEBUG=1` |

Глобальні опції стоять до імені команди. Опції після імені команди належать команді.
Приймаються обидві форми: `--format json` і `--format=json`. `--version` має пріоритет над
помилками розбору інших глобальних опцій; помилка розбору має пріоритет над `--help`.

Помилки розбору аргументів команди (`ArgReader`): `unknown option '--x' for '<cmd>'. Run 'arv <cmd>
--help'.`, `option '--x' requires a value.`, `option '--x' specified more than once.`,
`option '--x' does not take a value.` — усі з префіксом `arv: ` і кодом 1.

## `arv --version`

stdout, один рядок, закінчується `\n`:

```text
arv 0.1.0+3f2a9c1
```

- `0.1.0` — версія продукту з `Directory.Build.props`.
- `+3f2a9c1` — перші 7 символів SHA коміту збірки (SDK вбудовує повний SHA); відсутній, якщо збірка поза git або без комітів.
- Працює поза git-репозиторієм, не відкриває базу, не звертається до `git`.

## `arv --help` / `arv`

stdout, код 0:

```text
arv — local review between a coding agent and a human

Usage: arv [--format toon|json] [--debug] <command> [args]

Commands:
  <name>    <однорядковий опис>
  ...

Run 'arv <command> --help' for command options.
```

Перелік команд будується з реєстру; у 001 він може бути порожнім, тоді рядок `Commands:`
супроводжується `  (none yet)`.

## Помилки

| Ситуація | stderr | Код |
|---|---|---|
| невідома команда `foo` | `arv: unknown command 'foo'. Run 'arv --help'.` | 1 |
| невідома глобальна опція | `arv: unknown option '--x'. Run 'arv --help'.` | 1 |
| `--format` з недопустимим значенням | `arv: invalid --format 'x' (expected toon or json).` | 1 |
| `--format` без значення | `arv: option '--format' requires a value (toon or json).` | 1 |
| поза git-репозиторієм (команда потребує сховища) | `arv: not inside a git work tree.` | 1 |
| bare-репозиторій | `arv: bare repositories are not supported.` | 1 |
| `git` не знайдено | `arv: git executable not found in PATH.` | 1 |
| `.arv` не тека / немає доступу | `arv: cannot use '<шлях>': <причина>.` | 1 |
| база новіша за бінарник | `arv: database schema v<N> is newer than this arv supports (v<M>). Update arv.` | 1 |
| системна SQLite старіша за 3.37.0 | `arv: system SQLite <v> is too old; arv requires 3.37.0 or newer.` | 1 |
| файл бази пошкоджений / не SQLite | `arv: '<шлях>' is not a valid arv database: <причина>.` | 1 |
| будь-яка інша неперехоплена помилка | `arv: <повідомлення>` (+ стек з `--debug`) | 1 |

Повідомлення в stderr — англійською, одним рядком, з префіксом `arv: `. Формат повідомлень
у stderr не є машинним контрактом; машинний контракт — код виходу і stdout.

## Коди виходу

Як у розділі 4.3 плану. У 001 використовуються лише `0` і `1`; `2` і `3` зарезервовані за
командами 005/006.
