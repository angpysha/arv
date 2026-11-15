# Data Model: Foundation (001)

Джерело істини — `docs/plan.md`, розділ 4.1. Цей документ фіксує, як модель лягає у схему
SQLite першої міграції. Нових полів відносно плану немає.

## Загальні правила

- Файл: `<корінь worktree>/.arv/arv.db`; поруч `.arv/.gitignore` з рядками `arv.db`,
  `arv.db-wal`, `arv.db-shm`.
- Кожне з'єднання вмикає: `PRAGMA foreign_keys = ON`, `PRAGMA busy_timeout = 10000`. Режим
  `journal_mode = WAL` встановлюється при створенні бази і зберігається у файлі.
- Версія схеми — `PRAGMA user_version`. Порожній файл = версія 0. Перша міграція переводить на 1.
- Ключі — `INTEGER PRIMARY KEY` (rowid). Читабельні ідентифікатори для агента (`r_12`, `t3`) —
  представлення цих ключів, їх формує спека 002.
- Час — `TEXT` у форматі ISO 8601 UTC з мілісекундами: `2026-11-15T20:52:03.123Z` (FR-018a).
  Перевіряється `CHECK (created_at GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]T*Z')`.
- Логічні поля — `INTEGER` зі значеннями 0/1 і `CHECK`.
- Видалення рядків у MVP не передбачене; зовнішні ключі — `ON DELETE RESTRICT` (типово).
- Усі таблиці `STRICT` (R-SQL-4); при відкритті перевіряється `sqlite_version() >= 3.37.0`.

## Сутності

### review

| Поле | Тип | Обмеження |
|---|---|---|
| id | INTEGER | PK |
| branch | TEXT | NOT NULL, не порожній |
| target_branch | TEXT | NOT NULL, не порожній |
| kind | TEXT | NOT NULL, DEFAULT `'code'`, CHECK IN (`code`, `spec`, `plan`, `tasks`) |
| feature | TEXT | NULL |
| status | TEXT | NOT NULL, DEFAULT `'open'`, CHECK IN (`open`, `approved`, `closed`) |
| created_at | TEXT | NOT NULL, ISO 8601 UTC |

- `CREATE UNIQUE INDEX ux_review_open_branch ON review(branch) WHERE status = 'open'` —
  щонайбільше одне відкрите рев'ю на гілку (FR-019).
- Значення `spec`, `plan`, `tasks` зарезервовані (спека 009), але дозволені схемою, щоб
  не знадобилася міграція з перебудовою таблиці.

Переходи статусу (виконує спека 002, схема лише обмежує значення):
`open → approved`, `open → closed`, `approved → closed`.

### round

| Поле | Тип | Обмеження |
|---|---|---|
| id | INTEGER | PK |
| review_id | INTEGER | NOT NULL, FK → review(id) |
| number | INTEGER | NOT NULL, CHECK ≥ 1 |
| base_sha | TEXT | NOT NULL |
| head_sha | TEXT | NOT NULL |
| tree_hash | TEXT | NOT NULL |
| summary | TEXT | NOT NULL |
| verdict | TEXT | NOT NULL, DEFAULT `'pending'`, CHECK IN (`pending`, `approved`, `changes_requested`) |
| verdict_note | TEXT | NULL |
| created_at | TEXT | NOT NULL, ISO 8601 UTC |

- `UNIQUE (review_id, number)` — номери раундів унікальні в межах рев'ю.
- `UNIQUE (id, review_id)` — ціль для складених зовнішніх ключів нижче.
- Індекс `ix_round_review` на `review_id` покривається унікальним `(review_id, number)`.

### thread

| Поле | Тип | Обмеження |
|---|---|---|
| id | INTEGER | PK |
| review_id | INTEGER | NOT NULL, FK → review(id) |
| round_id | INTEGER | NOT NULL; `(round_id, review_id)` FK → round(id, review_id) |
| file | TEXT | NOT NULL, не порожній; шлях відносно кореня, з `/` |
| side | TEXT | NOT NULL, CHECK IN (`old`, `new`) |
| line_start | INTEGER | NOT NULL, CHECK ≥ 1 |
| line_end | INTEGER | NOT NULL, CHECK ≥ line_start |
| type | TEXT | NOT NULL, CHECK IN (`blocking`, `suggestion`, `question`, `nit`) |
| status | TEXT | NOT NULL, DEFAULT `'open'`, CHECK IN (`open`, `resolved`) |
| is_lesson | INTEGER | NOT NULL, DEFAULT 0, CHECK IN (0, 1) |

- Складений FK гарантує, що раунд створення належить тому самому рев'ю.
- Індекси: `ix_thread_review (review_id, status)`, `ix_thread_round (round_id)`.
- Якір незмінний після створення (правило плану); схема цього не забороняє, стежить код 002.

### comment

| Поле | Тип | Обмеження |
|---|---|---|
| id | INTEGER | PK |
| thread_id | INTEGER | NOT NULL, FK → thread(id) |
| round_id | INTEGER | NOT NULL, FK → round(id) |
| author | TEXT | NOT NULL, CHECK IN (`human`, `agent`) |
| body | TEXT | NOT NULL, не порожній |
| created_at | TEXT | NOT NULL, ISO 8601 UTC |

- Індекс `ix_comment_thread (thread_id, id)`.
- Перевірка «раунд коментаря належить рев'ю треда» потребувала б тригера; не робимо, стежить
  код 002.

## Зв'язки

```text
review 1 ── * round
review 1 ── * thread ── * comment
round  1 ── * thread   (раунд створення)
round  1 ── * comment  (раунд, у якому залишено)
```

## Міграції

| Версія | Вміст |
|---|---|
| 0 → 1 | `CREATE TABLE review/round/thread/comment` з обмеженнями та індексами вище |

Правила (FR-020..FR-023):

- Міграція — пронумерований SQL-скрипт, вкладений у `Arv.Core` як ресурс; номер файлу = цільова
  версія. Нова міграція — новий файл, наявні не змінюються.
- Відкриття: `busy_timeout` → (якщо файл новий) `journal_mode=WAL` → `BEGIN IMMEDIATE` →
  повторне читання `user_version` → застосування відсутніх міграцій по порядку →
  `PRAGMA user_version = N` → `COMMIT`. Будь-яка помилка — `ROLLBACK`, база без змін.
- `user_version` більша за останню відому міграцію → помилка «база новіша за arv», без запису.
- Файл, що не є базою SQLite (`SQLITE_NOTADB`), → помилка, файл не чіпається.
