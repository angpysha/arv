# Contract: адреси UI і використання API (004)

UI нових контрактів API не вводить, а користується
[rest-api.md](../../003-daemon-api/contracts/rest-api.md) і
[events.md](../../003-daemon-api/contracts/events.md) 003. Тут зафіксовано лише те, що UI
показує назовні: адреси екранів (FR-003) і які запити шле кожна дія. Тест повного циклу
(`ReviewUiCycleTests`) відтворює саме ці запити.

## Адреси

| Адреса | Екран |
|---|---|
| `/` | список рев'ю |
| `/reviews/{id}` | рев'ю, diff останнього раунду |
| `/reviews/{id}?round={n}` | рев'ю, diff раунду `n` від бази |
| `/reviews/{id}?from={a}&to={b}` | рев'ю, interdiff `a → b` |
| будь-що інше | «сторінку не знайдено» з посиланням на `/` |

- `{id}` має вигляд `r_<n>` (як у REST). Неправильний id — екран помилки, без запиту.
- `?round` і `?from/to` взаємовиключні. Якщо задано обидва, діє `from/to`.
- Interdiff завжди показується як `a < b`: адреса з `a > b` переписується (`replaceState`) на
  `?from=b&to=a`. `a = b` показує порожній interdiff з поясненням.
- Номер раунду поза наявними — помилка «round not found» на екрані рев'ю, перемикач раундів
  лишається.
- Перехід між екранами — `pushState`; «назад» і «вперед» працюють (`popstate`).
- Додатково (не частина адреси, не зберігається): фільтр тредів і згорнуті файли.

## Запити за діями

| Дія UI | Запит |
|---|---|
| відкрити список | `GET /api/reviews` |
| відкрити рев'ю | `GET /api/reviews/{id}`, далі `GET /api/reviews/{id}/rounds/{n}/diff` або `GET /api/reviews/{id}/diff?from={a}&to={b}` |
| новий тред | `POST /api/reviews/{id}/threads` `{"round", "file", "side", "line_start", "line_end", "type", "body"}`; `round` — показаний раунд або `to` interdiff |
| відповідь | `POST /api/threads/{t}/comments` `{"body"}` |
| розв'язати / відкрити | `PATCH /api/threads/{t}` `{"status": "resolved"}` / `{"status": "open"}` |
| урок | `PATCH /api/threads/{t}` `{"is_lesson": true}` / `false` |
| вердикт | `POST /api/reviews/{id}/rounds/{last}/verdict` `{"verdict", "note"}`; порожня примітка → `null` |
| живі оновлення | `GET /api/events` (`EventSource`) |

- Усі записи мають `Content-Type: application/json`. Браузер сам додає `Origin` того самого origin,
  і демон його приймає.
- Після успішного запису UI перечитує `GET /api/reviews/{id}` (стан) і не чекає події.
- Помилки: показ `error.message`. Поведінка за `code`: `conflict` → рев'ю тільки для читання і
  перечитування стану; `invalid` на вердикті → перечитування стану (раунд міг змінитися);
  `not_found` → екран «не знайдено»; `busy`/`internal` → повідомлення з можливістю повторити.

## Dev-режим (`npm run dev`)

- Vite проксує `/api` на `http://127.0.0.1:${ARV_PORT:-7878}` з `changeOrigin: true` і
  переписаним `Origin` на адресу демона, інакше записи отримують 403 (rest-api.md). Для SSE проксі
  не буферизує.
- Змінна `ARV_PORT` читається у `vite.config.ts`, тож скрипти npm однакові на macOS і Windows.
