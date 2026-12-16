# Contract: REST і SSE для уроків (007, доповнення 003)

Доповнює [003 rest-api.md](../../003-daemon-api/contracts/rest-api.md) і
[events.md](../../003-daemon-api/contracts/events.md). Усі загальні правила 003 діють: `snake_case`,
усі ключі присутні (`null` замість відсутнього), записи з `Content-Type: application/json`, перевірки
`Host`/`Origin`, невідомі ключі → 400 `invalid_request`, автор записів — завжди `human`. Зміни
адитивні: наявні ключі, ендпоінти й події не змінюються.

## Об'єкт `LessonProposal`

```json
{
  "kind": "new",
  "status": "pending",
  "author": "agent",
  "round": 2,
  "title": "Compare strings ordinally",
  "body": "Pass StringComparison.Ordinal …",
  "repeats": null,
  "lesson": null,
  "note": null,
  "created_at": "2026-11-25T10:21:03.123Z",
  "decided_at": null
}
```

| Ключ | Значення |
|---|---|
| `kind` | `new`, `repeat` |
| `status` | `pending`, `approved`, `rejected`, `superseded`, `withdrawn` |
| `author` | `agent`, `human` |
| `round` | номер раунду рев'ю на момент пропозиції |
| `title`, `body` | для `new`: затверджені, якщо `approved`, інакше запропоновані; для `repeat` — `null` |
| `repeats` | id уроку для `repeat`, інакше `null` |
| `lesson` | id уроку після затвердження, інакше `null` |
| `note` | примітка відхилення або `null` |
| `decided_at` | час рішення або `null` для `pending` |

## Зміна `Thread`

Новий ключ `lesson` (після `is_lesson`): `LessonProposal` — поточна пропозиція треда (`pending`, інакше
`approved`, інакше найновіша з решти) — або `null`, коли пропозицій немає. Стосується всіх відповідей,
що повертають `Thread` (`GET /api/reviews/{id}`, `POST …/threads`, `PATCH /api/threads/{id}` тощо).

## Об'єкт `Lesson`

```json
{
  "id": "compare-strings-ordinally",
  "title": "Compare strings ordinally",
  "count": 2,
  "created": "2026-11-25",
  "updated": "2026-11-26",
  "body": "Pass StringComparison.Ordinal …",
  "file": ".arv/lessons/compare-strings-ordinally.md",
  "occurrences": [
    {"date": "2026-11-25", "store_key": "3f9a0c1b2d4e", "review": "r_1", "thread": "t3",
     "branch": "claude/007-lessons", "file": "src/Arv.Core/Lessons/LessonId.cs", "line_start": 41, "line_end": 48}
  ]
}
```

## Ендпоінти

### `GET /api/lessons`

200: `{"lessons": [Lesson, ...], "skipped": ["<path>", ...], "store_key": "<key>"}` — порядок як у
`arv lesson list` (`count` спадно, `id` ординально); `skipped` — пропущені файли (відносно кореня, `/`);
`store_key` — ключ бази цього worktree: походження з тим самим ключем — рев'ю, які UI може відкрити
(`/reviews/{review}`). Теки немає — обидва масиви порожні.

### `POST /api/threads/{t}/lesson/approve`

Тіло: `{}` або `{"title": "…", "body": "…"}` (обидва ключі разом; лише для `new`). 200: `Thread` після
затвердження. Записує файл уроку (contracts/lesson-file.md).

Помилки: 400 `invalid_id`; 400 `invalid_request` (лише один з `title`/`body`, невідомий ключ, не рядок);
400 `invalid` (тред не позначено; немає `pending`; правка для `repeat`; назва/текст поза обмеженнями;
урок для повтору зник або пошкоджений); 404 `not_found` (тред); 409 `conflict` (рев'ю закрите); 403,
415; 500 `internal` (не вдалося записати файл; пропозиція лишається `pending`).

### `POST /api/threads/{t}/lesson/reject`

Тіло: `{"note": "Too generic"}` (обов'язковий, непорожній після обрізання, ≤ 2 000). 200: `Thread`.
Помилки: 400 `invalid_id` / `invalid_request` / `invalid` (немає `pending`, порожня примітка), 404,
409, 403, 415.

### `POST /api/threads/{t}/lesson`

Пропозиція людини, затверджена одразу (US5). Тіло: `{"title": "…", "body": "…"}` або
`{"repeats": "<lesson-id>"}`. Наявна `pending` пропозиція агента стає `superseded`. 200: `Thread`.
Помилки: як у `approve`, плюс 400 `invalid` (урок треда вже затверджено; неправильний id уроку).

## Подія SSE

| `event` | `data` | Коли |
|---|---|---|
| `lesson.updated` | `{"review": "r_12", "thread": "t3", "status": "pending"}` | нова пропозиція уроку або зміна її стану |

- Порядок у межах одного виявлення — після `comment.created`; усередині — за id пропозиції.
- Пропозиція, що замінила іншу: дві події (`superseded` для старої, `pending` для нової) з тим самим
  `thread`.
- Зняття позначки «урок» з `pending`: `thread.updated` і `lesson.updated` (`withdrawn`).
- Сторінка `/lessons` UI перечитує `GET /api/lessons` на будь-яку відому подію, бо файли подій не
  дають (ручні правки файлів видно після перечитування сторінки).
