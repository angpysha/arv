# Implementation Plan: Review UI

**Branch**: `004-review-ui` (робоча гілка worktree: `claude/004-review-ui-3414fe`) | **Date**: 2026-11-23 | **Spec**: [spec.md](spec.md)

**Status**: Approved (контрольна точка 2 пройдена 2026-11-23)

**Input**: Feature specification from `specs/004-review-ui/spec.md`

## Summary

Вебінтерфейс людини для `arv`: список рев'ю, diff раунду чи interdiff з тредами на рядках і
діапазонах, типи тредів, урок, вердикт, живі оновлення. Це React-застосунок у `web/` на наявному
стеку 001 (Vite 8.3.8, React 19.3.1, TypeScript 7.0.2). Додаються Tailwind 4 (стилі, лише збірка) і
vitest (тести чистої логіки). Diff малює власний компонент над структурованою моделлю 003
(R-DIFF-1). UI говорить лише з REST і SSE 003 і контрактів не змінює. Збірка, як і раніше, іде
через `dotnet publish`: `web/dist` вкладається в один AOT-бінарник. Критерій готовності
перевіряють .NET-тест повного циклу на справжньому `arv serve` з тими самими запитами, що шле UI, і
ручний прохід у браузері на AOT-бінарнику.

## Рішення власника (контрольна точка 1, 2026-11-23)

| Питання | Рішення |
|---|---|
| Diff-компонент (§9 004) | власний рендерер, без бібліотеки; стилі Tailwind, «гарний інтерфейс» |
| Автотест критерію готовності | .NET-тест циклу через REST + `arv show`/`wait`; тест роздачі UI; vitest для чистої логіки |
| Нові треди в interdiff | лише нова сторона, якір на новіший раунд |
| Мова UI | англійська |

`docs/plan.md` змінено: §2, рядок «Фронт», і §9, рядок 004 закрито.

## Technical Context

**Language/Version**: TypeScript 7.0.2 (`tsc -b`), React 19.3.1, Vite 8.3.8, Node 24 (npm 11) для
збірки. C# (.NET 11, SDK 11.0.100) лише для нових тестів.

**Primary Dependencies** (нові, закріплені точно, devDependencies; принцип VI):

| Пакет | Версія | Навіщо | Чому не стандартне | Рантайм / AOT |
|---|---|---|---|---|
| `tailwindcss` | 4.3.5 | утилітарні стилі (рішення власника) | без нього — ручний CSS для всього UI | лише збірка → статичний CSS; на бінарник і AOT не впливає |
| `@tailwindcss/vite` | 4.3.5 | інтеграція з Vite без PostCSS-конфігу | — | лише збірка |
| `vitest` | 5.1.0 | юніт-тести `src/lib` (FR-037) | `node:test` не розуміє TS/ESM-аліасів Vite без додаткових кроків | лише тести |

Рантаймових npm-залежностей, крім React, немає. Роутер, клієнт API, іконки — власний код
(R-ROUTE-1, R-DATA-1). Нових NuGet немає.

**Storage**: немає. Схема БД не змінюється, міграцій немає.

**Testing**:
- `npm test` (`vitest run`, середовище `node`): `src/lib/*.test.ts`.
- `dotnet test`: нові `tests/Arv.Cli.Tests/ReviewUiCycleTests.cs` і
  `tests/Arv.Cli.Tests/WebUiServingTests.cs` на `TempGitRepo` + `ServeProcess` + `ArvProcess`
  (наявна інфраструктура 003/005, без змін).
- `ARV_PUBLISH_TEST=1`: наявний `PublishTests` (AOT без IL-попереджень, один файл).
- Ручний прохід у вбудованому браузері (preview) на AOT-бінарнику, записаний у quickstart.

**Target Platform**: сучасні браузери (Chrome, Safari, Firefox, Edge). Збірка перевіряється на
macOS arm64, Windows x64 — CI (R-STYLE-1). Windows не стверджується.

**Project Type**: SPA, вбудована в CLI-бінарник з локальним вебсервером.

**Performance Goals**: дія агента з'являється в UI ≤ 2 с (SC-002; демон дає ≤ 1 с, UI додає
debounce 150 мс і REST-запит). Diff 100 файлів / 5 000 рядків — перша поява ≤ 2 с (SC-003).
Бандл JS+CSS (gzip) орієнтовно ≤ 150 КБ.

**Constraints**:
- Жодних запитів поза origin демона (SC-004): ні шрифтів, ні CDN, ні телеметрії.
- `base: '/'` у Vite (R-ROUTE-1), бо прямі адреси екранів.
- Текст коду й коментарів — лише як текст, без `dangerouslySetInnerHTML`.
- npm-скрипти без shell-специфіки: `vite`, `tsc -b && vite build`, `vitest run`. `&&` працює і в
  `cmd.exe`, і в `sh`, і вже є в скрипті 001.
- Шляхи файлів — непрозорі рядки, без розбиття за `/` чи `\`. `\r` обробляється `splitCr`.
- Межі файлів: `web/**` і нові файли тестів у `tests/Arv.Cli.Tests/`. `src/Arv.Cli/Commands/`,
  `Arv.Core` і контракти 003 не змінюються (паралельна 006). Зміна `src/Arv.Cli/Web` не
  очікується.

**Scale/Scope**: ~25 файлів TS/TSX у `web/src` (~2 000–2 500 LOC), ~6 тестових файлів vitest, 2
тестові класи .NET.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Принцип | Як дотримано | Стан |
|---|---|---|
| I. Local-first | UI ходить лише на свій origin (`/api`), ресурси вбудовані, системні шрифти; SC-004 перевіряється вручну (Network) | ✅ |
| II. AOT без компромісів | C#-продакшн-коду не додається; `web/dist` — embedded resources через конвеєр 001; `PublishTests` з `ARV_PUBLISH_TEST=1` | ✅ |
| III. Агент — користувач першого класу | CLI-виводи не змінюються; тест циклу перевіряє, що агент бачить дії людини в `show`/`wait` | ✅ |
| IV. Не чіпати роботу користувача | UI не має доступу до git; лише REST 003 | ✅ |
| V. Гейт | не зачіпається; вердикт іде через ядро, як і раніше | ✅ |
| VI. Мінімум залежностей | 3 dev-залежності, обґрунтовані вище; рантайм — лише React; diff-бібліотеку відкинуто (R-DIFF-1) | ✅ |
| VII. Тести на реальному git | `ReviewUiCycleTests` на `TempGitRepo` і справжньому `arv serve`, без моків; тест на критерій готовності є | ✅ |

Порушень немає, Complexity Tracking порожній. Повторна перевірка після Phase 1: data-model і
контракт адрес нових залежностей не додали, стан той самий.

## Project Structure

### Documentation (this feature)

```text
specs/004-review-ui/
├── plan.md              # цей файл
├── research.md          # R-DIFF-1 … R-PERF-1
├── data-model.md        # типи API і стан вкладки
├── quickstart.md        # перевірка, «Фактичні результати»
├── contracts/
│   └── ui-routes.md     # адреси екранів і запити за діями
├── checklists/requirements.md
└── tasks.md             # /speckit-tasks
```

### Source Code (repository root)

```text
web/
├── package.json             # + tailwindcss, @tailwindcss/vite, vitest; скрипт test
├── package-lock.json
├── vite.config.ts           # base '/', tailwind(), dev-проксі /api (ARV_PORT), test: {environment: 'node'}
├── tsconfig.json            # без змін або + include тестів
├── index.html
└── src/
    ├── main.tsx             # корінь, DraftsProvider, EventsProvider, Router
    ├── index.css            # @import "tailwindcss"; @theme; темна тема
    ├── api/
    │   ├── types.ts         # дзеркало контракту 003
    │   ├── client.ts        # fetch-обгортка, ApiError, 5 операцій читання і 5 запису
    │   └── events.ts        # EventSource, стан з'єднання, підписка
    ├── lib/                 # чиста логіка, покрита vitest
    │   ├── route.ts         + route.test.ts
    │   ├── text.ts          + text.test.ts          (splitCr, формат часу, коротке sha)
    │   ├── selection.ts     + selection.test.ts     (lineSide, selectRange)
    │   ├── placement.ts     + placement.test.ts     (placeThreads, canComment)
    │   ├── threads.ts       + threads.test.ts       (threadCounts, фільтр)
    │   └── refetch.ts       + refetch.test.ts       (planRefetch, debounce-збирач)
    ├── state/
    │   ├── useApi.ts        # хуки useReviewList / useReviewState / useDiff з номерами запитів
    │   ├── drafts.tsx       # DraftsProvider
    │   └── router.tsx       # useRoute, navigate, Link
    └── ui/
        ├── App.tsx, Layout.tsx, ConnectionBanner.tsx, NewRoundNotice.tsx, ErrorView.tsx
        ├── ReviewListPage.tsx
        ├── ReviewPage.tsx, ReviewHeader.tsx, RoundSwitcher.tsx, VerdictPanel.tsx
        ├── FileList.tsx, FileDiff.tsx, DiffTable.tsx, DiffRow.tsx
        ├── ThreadCard.tsx, NewThreadForm.tsx, ReplyForm.tsx, OutsideThreads.tsx
        └── badges.tsx, icons.tsx   # бейджі статусів/типів, inline SVG

tests/Arv.Cli.Tests/
├── ReviewUiCycleTests.cs    # SC-001 через REST, як UI, + arv wait/show/reply/submit
└── WebUiServingTests.cs     # прямі адреси → index.html; ресурси з index.html → правильний тип
```

**Structure Decision**: увесь продакшн-код — у `web/src`, з розділенням на `api` (контракт),
`lib` (чисті функції з тестами), `state` (хуки й провайдери) і `ui` (компоненти). C#-продакшн не
змінюється: вбудовування й роздача вже є в 001/003. Нові .NET-тести — окремі файли в
`tests/Arv.Cli.Tests`, тож з 006 не конфліктують.

## Дизайн інтерфейсу (напрям)

- **Макет**: верхня панель (логотип `arv`, хлібні крихти, індикатор з'єднання). Екран рев'ю: шапка з гілкою, статусом і вердиктом; ліва колонка — перелік файлів і
  лічильники тредів (на вузьких екранах згортається); праворуч — diff. Панель вердикту закріплена
  в шапці.
- **Мова форм**: нейтральна сіра палітра (`zinc`), акцент `indigo`. Типи тредів мають власний
  колір і значок: `blocking` — червоний, `suggestion` — синій, `question` — фіолетовий, `nit` —
  сірий. Вердикти: `approved` — зелений, `changes_requested` — бурштиновий, `pending` — сірий.
  Завжди є текст або значок, не лише колір.
- **Diff**: моноширинний шрифт, номери рядків — кнопки у гуттері, фон доданих і видалених рядків
  приглушений, діапазон вибору — смуга акценту. Віджети тредів — картки з відступом на ширину
  гуттера.
- **Темна тема** — через `prefers-color-scheme` (варіант `dark:` Tailwind).

## Порядок і делегування

1. **Основа** (оркестратор + 1 субагент): залежності, `vite.config.ts`, `index.css`, `api/*`,
   `lib/*` з тестами. Рішення R-SEL-1 і R-PLACE-1 — найризиковіша логіка, тому тести пишуться
   разом з нею.
2. **Паралельно** (субагенти, різні файли):
   - A — .NET-тести `ReviewUiCycleTests` і `WebUiServingTests` (лише `tests/Arv.Cli.Tests/`);
   - B — `state/*` і екрани списку та рев'ю без diff;
   - C — diff-компоненти (`FileDiff`, `DiffTable`, `DiffRow`, треди, форми).
3. **Інтеграція і полірування** (оркестратор): живі оновлення, банери, перевірка в браузері,
   правки дизайну.
4. **Перевірка**: `npm test`, `dotnet test`, `ARV_PUBLISH_TEST=1`, ручний сценарій SC-001 на
   AOT-бінарнику в preview, «Фактичні результати» в quickstart.

Кожне доручення субагенту повторює вимоги Windows (FR-035: шляхи з `\` і `/`, `\r\n`, npm-скрипти
без bash; у C# — `Path.Combine`, ординальні порівняння, інваріантна культура) і межі файлів
(не чіпати `src/Arv.Cli/Commands/`, `Arv.Core`, контракти 003).

## Ризики

| Ризик | Пом'якшення |
|---|---|
| Нативні бінарники Tailwind/Vite на Windows CI | lock-файл з усіма платформами; CI на `windows-2025` після першого пушу |
| Зміна `base` ламає щось у 001/003 | `WebUiServingTests` і наявні `StaticWebTests`/`EmbeddedWebTests` |
| Великий diff гальмує | `content-visibility`, згортання великих файлів (R-PERF-1), ручна перевірка SC-003 |
| Подія між запитом і відповіддю дає застарілий стан | номери запитів (R-DATA-1) і перечитування після `ready` |
| Конфлікт злиття з 006 у `docs/plan.md` §9 | сусідні рядки; розв'язується тривіально під час злиття |

## Complexity Tracking

Порушень конституції немає.
