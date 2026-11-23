---
description: "Task list for 004 review-ui"
---

# Tasks: Review UI

**Input**: `specs/004-review-ui/`: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md),
[data-model.md](data-model.md), [contracts/ui-routes.md](contracts/ui-routes.md), [quickstart.md](quickstart.md).
API: [rest-api.md](../003-daemon-api/contracts/rest-api.md), [events.md](../003-daemon-api/contracts/events.md).

**Tests**: обов'язкові (FR-037, конституція VII). vitest — для `web/src/lib`. .NET — тест повного
циклу і тест роздачі UI.

**Спільні правила для кожної задачі** (повторюються в кожному дорученні субагенту):

- **Windows-сумісність (FR-035, FR-002b 001)**: npm-скрипти без bash-специфіки (без `export`, `$VAR`,
  `rm -rf`, одинарних лапок у JSON-скриптах); змінні середовища читаються в `vite.config.ts` через
  `process.env`. Шляхи файлів diff — непрозорі рядки, без розбиття за `/` чи `\`, порівняння
  ординальні (`===`). `\r` у кінці тексту рядка обробляється `splitCr`. У C#: `Path.Combine`,
  `StringComparison.Ordinal`, `CultureInfo.InvariantCulture`, `\r\n` у виводі процесів
  нормалізується перед порівнянням. На Windows не запускати й не стверджувати, що працює.
- **Межі файлів**: `web/**` і нові файли `tests/Arv.Cli.Tests/ReviewUiCycleTests.cs`,
  `tests/Arv.Cli.Tests/WebUiServingTests.cs`. НЕ чіпати `src/Arv.Cli/Commands/`, `src/Arv.Core/`,
  `specs/003-*/contracts/`, наявні тести і `TestSupport` (лише використовувати). Міграцій немає.
- **Залежності**: лише закріплені в plan.md (`tailwindcss` 4.3.5, `@tailwindcss/vite` 4.3.5,
  `vitest` 5.1.0), точні версії без `^`/`~`. Жодних інших пакетів без оркестратора.
- **Local-first**: жодних зовнішніх URL (шрифти, CDN, зображення). Текст коду й коментарів — лише як
  текст (без `dangerouslySetInnerHTML`). Мова інтерфейсу — англійська.
- **Перевірка**: `cd web && npm run build && npm test` зелені; для .NET — `dotnet test` зелений.

## Format: `[ID] [P?] [Story] Description`

## Phase 1: Setup

- [X] T001 Додати devDependencies `tailwindcss@4.3.5`, `@tailwindcss/vite@4.3.5`, `vitest@5.1.0` (точні версії) у web/package.json і web/package-lock.json (`npm install -E`), скрипт `"test": "vitest run"`; переконатися, що lock містить нативні пакети всіх платформ (`@tailwindcss/oxide-win32-x64-msvc` тощо) (R-STYLE-1, R-TEST-1)
- [X] T002 Оновити web/vite.config.ts: `base: '/'` (R-ROUTE-1), плагін `tailwindcss()`, dev-проксі `/api` → `http://127.0.0.1:${process.env.ARV_PORT ?? 7878}` з `changeOrigin: true` і переписаним `Origin` (R-DEV-1, ui-routes.md), `test: { environment: 'node', include: ['src/**/*.test.ts'] }`; web/src/index.css з `@import "tailwindcss";`, токени теми (`@theme`), системні шрифти, темна тема за `prefers-color-scheme`; web/index.html — заголовок `arv`, `<meta name="color-scheme" content="light dark">`

---

## Phase 2: Foundational (блокує всі історії)

- [X] T003 [P] Типи контракту 003 у web/src/api/types.ts (data-model.md, «Типи API»): переліки як union-рядки, усі поля, `null` там, де контракт дозволяє
- [X] T004 Клієнт у web/src/api/client.ts: `ApiError {status, code, message}` (тіло помилки `{"error":{code,message}}`, а за невідповідного тіла — `code: 'internal'` з текстом статусу), `listReviews`, `getReview`, `getRoundDiff`, `getInterdiff`, `createThread`, `addComment`, `patchThread`, `setVerdict`; відносні шляхи `/api/...`, `Content-Type: application/json` на записах; id у шляху через `encodeURIComponent`
- [X] T005 [P] Маршрути в web/src/lib/route.ts + web/src/lib/route.test.ts: `parseRoute(pathname, search)` / `formatRoute(route)` за ui-routes.md (список, рев'ю, `?round`, `?from&to` з нормалізацією `a<b` і ознакою «треба replaceState», неправильний id → not_found, `from/to` перемагає `round`, нечислові та < 1 → not_found)
- [X] T006 [P] Текст і формати в web/src/lib/text.ts + web/src/lib/text.test.ts: `splitCr` (лише один кінцевий `\r`; `\r` усередині лишається), `shortSha`, `formatTime` (відносний і абсолютний, інваріантний формат `en`), `pluralize`
- [X] T007 [P] Вибір рядків у web/src/lib/selection.ts + web/src/lib/selection.test.ts (R-SEL-1): `lineSide(line, gutter)`, `selectRange(hunkIndex, lines, anchor, target, mode)` → `{side, line_start, line_end}` або відмова з причиною (інший ханк, інша сторона, рядок без номера на стороні, `old` в interdiff); діапазон у зворотному порядку нормалізується; рядки без номера на стороні пропускаються
- [X] T008 [P] Розміщення тредів у web/src/lib/placement.ts + web/src/lib/placement.test.ts (R-PLACE-1, data-model.md): `placeThreads(diff, threads, rounds, view)` → `byFile` (`path` → `"side:line"` → треди за id) і `outside`; позначка «from round N»; interdiff (`new` за новою стороною, `old` → outside); `old` у раунді `n` для треда раунду `k` лише за однакового `base_sha`; шляхи з `\` і `/` — без нормалізації; `canComment(file, view)` з причинами (binary, too large, без ханків, `old` в interdiff)
- [X] T009 [P] Треди й події в web/src/lib/threads.ts + web/src/lib/threads.test.ts (`threadCounts` за типами, уроки, розв'язані; `filterThreads(filter)`; `hasOpenBlocking`) і web/src/lib/refetch.ts + web/src/lib/refetch.test.ts (`planRefetch(event, route)` → `{list, state, diff, notice}` за R-SSE-1/FR-029–030; `createCoalescer(delayMs, run)`, який зливає пачку в один виклик, з тестом на фейкових таймерах vitest)
- [X] T010 Події в web/src/api/events.ts (R-SSE-1): один `EventSource('/api/events')`, стан `connecting|live|offline`, `ready` → `onReady`, розбір `data` JSON з ігноруванням невідомих типів/ключів і битих кадрів, підписка/відписка; React-обгортка `EventsProvider`/`useEvents` у web/src/state/events.tsx
- [X] T011 Стан і навігація: web/src/state/router.tsx (`RouterProvider`, `useRoute`, `navigate(route, {replace})`, `<Link>` з перехопленням кліку без модифікаторів, `popstate`), web/src/state/useApi.ts (`useReviewList`, `useReviewState(id)`, `useDiff(id, view)` з номерами запитів, `refetch`, станами `loading|ready|error` і збереженням попередніх даних під час перечитування), web/src/state/drafts.tsx (`DraftsProvider`, `useDraft(key)`)
- [X] T012 Каркас UI: web/src/main.tsx (провайдери), web/src/ui/App.tsx (перемикання екранів за маршрутом), web/src/ui/Layout.tsx (верхня панель: `arv`, хлібні крихти, індикатор з'єднання), web/src/ui/ConnectionBanner.tsx (FR-032), web/src/ui/ErrorView.tsx (not found / помилка API з `message` і «Retry»), web/src/ui/badges.tsx (статус рев'ю, вердикт, тип треда, статус треда, урок — текст + колір + значок), web/src/ui/icons.tsx (inline SVG)

**Checkpoint**: `npm run build` і `npm test` зелені, порожній застосунок відкривається через `arv serve`.

_Примітка реалізації_: `ConnectionBanner` живе в web/src/ui/Layout.tsx; спільні кнопки й стани — web/src/ui/kit.tsx; підписка на події екрана — web/src/state/live.ts; фільтр і лічильники тредів — web/src/ui/ThreadSummary.tsx; допоміжна чиста логіка diff — web/src/lib/diffRows.ts (+ тест).

---

## Phase 3: User Story 1 — список і diff раунду (P1) 🎯 MVP

**Goal**: людина бачить список рев'ю і diff останнього раунду з усіма видами файлів і рядків.

**Independent Test**: `submit` зі зміненим, новим, видаленим, перейменованим, бінарним і CRLF-файлом → `arv serve` → список і diff (quickstart, кроки 1–2).

- [X] T013 [P] [US1] Екран списку web/src/ui/ReviewListPage.tsx (FR-006, FR-007): картки/рядки рев'ю (id, `branch → target`, статус, раунд і вердикт, підсумок, відносний час, відкриті треди), порожній стан з `arv submit`, перехід у рев'ю
- [X] T014 [US1] Екран рев'ю web/src/ui/ReviewPage.tsx + web/src/ui/ReviewHeader.tsx (FR-008): шапка (гілка → ціль, статус, раунд, вердикт і примітка, підсумок, короткі sha), завантаження стану й diff за `view`, помилки (`not_found` рев'ю/раунду/знімка — diff недоступний, треди видно), режим лише для читання для `closed` (FR-005)
- [X] T015 [P] [US1] Перелік файлів web/src/ui/FileList.tsx (FR-008): шлях (`old_path → path` для renamed), статус, `+N −M`, позначки binary/too large/mode, лічильник відкритих тредів, перехід до файлу (якір), липка колонка на широкому екрані
- [X] T016 [US1] Diff файлу web/src/ui/FileDiff.tsx, web/src/ui/DiffTable.tsx, web/src/ui/DiffRow.tsx (FR-009–FR-012, R-CRLF-1, R-PERF-1): заголовок файлу зі згортанням, пояснення для binary/too large/порожнього/лише режиму, ханки із заголовком `@@ -a,b +c,d @@ header`, рядки з двома гуттерами, знаком `+`/`−`/` `, текстом у `white-space: pre`, `tab-size: 4`, бейджами `CRLF` і `no newline at end`, горизонтальна прокрутка; `content-visibility: auto`; файли > 1 500 рядків diff типово згорнуті; порожній diff — пояснення

**Checkpoint**: US1 перевіряється в браузері через `arv serve`.

---

## Phase 4: User Story 2 — треди й коментарі (P1)

**Goal**: тред на рядку чи діапазоні, типи, відповіді, розв'язання, показ відповідей агента.

**Independent Test**: створити два треди в UI, відповісти, розв'язати → `arv show` показує правильний відкритий тред.

- [X] T017 [US2] Вибір і форма в web/src/ui/DiffTable.tsx / web/src/ui/DiffRow.tsx: номери рядків — кнопки (клік — рядок, Shift+клік або Shift+Enter — діапазон через `selectRange`), підсвітка вибору, відмова з підказкою; web/src/ui/NewThreadForm.tsx під `line_end` (FR-013, FR-014): вибір типу (типово `suggestion`), textarea з чернеткою `useDraft`, Ctrl/Cmd+Enter — надіслати, Esc — скасувати з підтвердженням, якщо текст непорожній; надсилання `createThread` з `round` за FR-015; помилка показує `message`, текст лишається
- [X] T018 [US2] Картки тредів web/src/ui/ThreadCard.tsx + web/src/ui/ReplyForm.tsx (FR-016–FR-018): тип, статус, раунд створення (позначка «from round N» для іншого раунду), коментарі за id з автором `human`/`agent` (різний вигляд), відносним часом і текстом із збереженням переносів; відповідь; Resolve/Reopen; розв'язані згорнуті; підсвітка діапазону на наведення/розгортання; розміщення під рядками через `placeThreads`
- [X] T019 [US2] Підсумки й фільтр тредів у web/src/ui/ReviewHeader.tsx (або web/src/ui/ThreadSummary.tsx) (FR-021): кількість відкритих за типами, уроки, розв'язані; фільтр `open|resolved|lessons|all`, який впливає на показ карток у diff і в переліку поза diff

**Checkpoint**: US1+US2 — людина коментує в браузері, агент бачить у `arv show`.

---

## Phase 5: User Story 3 — вердикт (P1)

**Goal**: вердикт останнього раунду з приміткою, заміна, попередження про `blocking`.

**Independent Test**: `arv wait` у фоні → `changes_requested` в UI → `wait` дає код 2; новий раунд → `approved` → код 0.

- [X] T020 [US3] web/src/ui/VerdictPanel.tsx (FR-023–FR-025): для останнього раунду незакритого рев'ю — поточний вердикт, кнопки Approve / Request changes, примітка (чернетка `verdict:<id>`), діалог підтвердження при відкритих `blocking` з їх кількістю; для інших раундів і закритого рев'ю — лише читання; після запису — перечитування; `invalid` (раунд уже не останній) → перечитати і показати причину

**Checkpoint**: P1 завершено — повний цикл одного раунду в браузері.

---

## Phase 6: User Story 4 — раунди й interdiff (P2)

**Goal**: перемикач раундів, interdiff, треди попередніх раундів, перелік поза diff.

**Independent Test**: два `submit` → diff кожного раунду, interdiff 1→2, тред раунду 1 у раунді 2 (quickstart, крок 7).

- [X] T021 [US4] web/src/ui/RoundSwitcher.tsx (FR-026, FR-027): усі раунди (номер, вердикт, підсумок, час), режим interdiff з вибором `from`/`to` (типово передостанній → останній), зміна маршруту `navigate`; порожній interdiff — пояснення
- [X] T022 [US4] web/src/ui/OutsideThreads.tsx (FR-020): треди поза поточним diff з файлом, стороною, рядками, раундом, коротким текстом і переходом до `?round=<round треда>`; в interdiff — неактивна стара сторона і пояснення, чому файл поза diff раунду `to` не коментується (кешований список шляхів `getRoundDiff(to)` на час перегляду, data-model.md)

---

## Phase 7: User Story 5 — уроки (P2)

- [X] T023 [US5] Перемикач «Lesson» у web/src/ui/ThreadCard.tsx (FR-022) через `patchThread({is_lesson})`, бейдж уроку, лічильник і фільтр `lessons` (T019)

---

## Phase 8: User Story 6 — живі оновлення (P2)

**Goal**: дії агента й інших вкладок з'являються без перезавантаження, чернетки не губляться.

**Independent Test**: відкрите рев'ю + `arv reply` / `arv submit` з терміналу → зміни в UI ≤ 2 с, недописаний коментар на місці.

- [X] T024 [US6] Підключити події до екранів у web/src/ui/App.tsx / web/src/ui/ReviewPage.tsx / web/src/ui/ReviewListPage.tsx (FR-028–FR-032): після `ready` — перечитати поточний екран; події → `planRefetch` → `createCoalescer(150)`; web/src/ui/NewRoundNotice.tsx («Round N submitted — View», без автоперемикання); банер з'єднання; збереження прокрутки, розгорнутості і чернеток (стабільні ключі)

---

## Phase 9: Тести критерію готовності (.NET) і полірування

- [X] T025 [P] tests/Arv.Cli.Tests/ReviewUiCycleTests.cs (FR-037, SC-001): `TempGitRepo` на гілці `feature/x` → `arv submit` (ArvProcess) → `ServeProcess` → REST, як шле UI (ui-routes.md, «Запити за діями»), з `Origin: http://127.0.0.1:<port>` і `Content-Type: application/json`: `GET /api/reviews`, `GET /api/reviews/r_1`, `GET …/rounds/1/diff`, три `POST …/threads` (blocking/question на діапазоні/nit; `side` `new` і `old`), `POST …/verdict` `changes_requested` з приміткою → `arv wait --timeout 0` код 2 і містить примітку та три треди → `arv reply t1 -m … --fixed` → зміна файлу, `arv submit` → `GET …/diff?from=1&to=2` містить лише змінений файл → тред на новій стороні interdiff з `round: 2` → `PATCH` `is_lesson` і `resolved` → `POST …/rounds/2/verdict` `approved` → `arv show` і `arv wait` код 0, `verdict: approved`. Додатково: SSE `GET /api/events` бачить `comment.created` після `arv reply`. C#: ординальні порівняння, `Path.Combine`, нормалізація `\r\n`
- [X] T026 [P] tests/Arv.Cli.Tests/WebUiServingTests.cs (FR-003, R-ROUTE-1): через `ServeProcess` (або in-proc `TestDaemon`, якщо він роздає `EmbeddedWeb`) — `GET /`, `/reviews/r_1`, `/reviews/r_1?from=1&to=2` → 200 `text/html` з тим самим `index.html`; кожен `src`/`href` з `index.html` починається з `/` і віддається 200 з типом `text/javascript`/`text/css`; `Inconclusive`, якщо `EmbeddedWeb.IsAvailable` хибне
- [X] T027 Полірування дизайну й доступності (FR-036, plan «Дизайн інтерфейсу»): фокус видимий, клавіатурні дії, `aria-label` на кнопках-номерах і перемикачах, контраст у світлій і темній темах, вузький екран; перевірка в preview
- [X] T028 Повна перевірка: `cd web && npm ci && npm run build && npm test`; `dotnet test`; `ARV_PUBLISH_TEST=1 dotnet test` (AOT без IL-попереджень, один файл); розмір бандла записати
- [X] T029 Ручний сценарій SC-001 і «Інші перевірки» з quickstart.md на AOT-бінарнику у вбудованому браузері (preview), включно з SC-003 (100 файлів / 5 000 рядків) і SC-004 (лише запити до origin); показати власнику; записати «Фактичні результати» в specs/004-review-ui/quickstart.md
- [ ] T030 Нотатки: specs/004-review-ui/tasks.md усі `[X]`; нотатка в спільній теці сесій (004-progress.md); коміт у гілку worktree (без push і merge)

---

## Dependencies & Execution Order

- Phase 1 → Phase 2 → історії. T003, T005–T009 паралельні (різні файли). T004 після T003. T010–T012 після T003–T004.
- US1 (T013–T016) → US2 (T017–T019, бо діапазони живуть у `DiffTable`) → US3 (T020).
- US4 (T021–T022) після US2 (розміщення тредів). US5 (T023) після T018. US6 (T024) після T010 і екранів.
- T025 і T026 залежать лише від наявного API 003 і Phase 1 (`base: '/'`), тож ідуть паралельно з UI-задачами.
- T027–T030 — наприкінці.

## Parallel Execution

- **Хвиля A** (після T001–T002): субагент 1 — T003–T009 (`web/src/api/types.ts`, `client.ts`, `web/src/lib/**`); субагент 2 — T025–T026 (`tests/Arv.Cli.Tests/` нові файли).
- **Хвиля B** (після хвилі A): субагент 3 — T010–T013 (state, каркас, список); субагент 4 — T015–T016 (FileList, diff-компоненти). Файли не перетинаються; `ReviewPage.tsx` (T014) збирає їх, і це робить оркестратор.
- **Хвиля C**: T017–T024 — переважно в одних файлах (`DiffTable`, `ThreadCard`, `ReviewPage`), тому послідовно, одним субагентом або оркестратором.

## Implementation Strategy

1. MVP = Phase 1–5 (US1–US3): повний цикл одного раунду без живих оновлень.
2. Далі US4 (другий раунд), US6 (живі оновлення), US5 (уроки) — усі потрібні для SC-001.
3. Полірування, перевірки, демо власнику.
