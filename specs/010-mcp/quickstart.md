# Quickstart: 010 mcp

Перевірка критерію готовності 010 (`docs/plan.md` §5) і реєстрація сервера в агентах (OQ-4 A). Розділ
«Фактичні результати» заповнюється на етапі реалізації (US5, polish).

## Збірка і тести

```bash
dotnet test -p:ArvSkipWeb=true
```

```bash
ARV_PUBLISH_TEST=1 dotnet test
```

## Реєстрація

`arv` має бути в `PATH` (як для хуків 006).

### Claude Code

Сервер проєкту — `.mcp.json` у корені репозиторію (Claude Code попросить підтвердити його при першому
інтерактивному запуску; Copilot CLI теж його читає в довіреній теці):

```json
{"mcpServers":{"arv":{"type":"stdio","command":"arv","args":["mcp"]}}}
```

Або лише для себе:

```bash
claude mcp add arv -- arv mcp
```

Або на один запуск, без змін конфігурації:

```bash
claude --mcp-config /path/to/arv-mcp.json --strict-mcp-config
```

### Copilot CLI

Той самий `.mcp.json` у корені (лише в довіреній теці) або `~/.copilot/mcp-config.json` з тим самим
вмістом.

### VS Code (Copilot agent mode)

`.vscode/mcp.json`:

```json
{"servers":{"arv":{"type":"stdio","command":"arv","args":["mcp"]}}}
```

## Сценарій критерію готовності

1. Тимчасовий репозиторій з комітом на `main`, гілка `feature`, `arv init`, зміна файлу.
2. Агент (Claude Code з `--mcp-config`) викликає `mcp__arv__submit`, потім `mcp__arv__wait`.
3. Людина в UI (`arv serve`) лишає тред `blocking` і ставить `changes_requested`.
4. Агент виправляє файл, `mcp__arv__reply` з `fixed: true`, `mcp__arv__submit`, `mcp__arv__wait`.
5. Людина апрувить; агент робить `git add -A && git commit` у оболонці — хук гейта пропускає.

## Фактичні результати

2026-12-06, macOS 27.0.1 arm64, .NET SDK 11.0.100, гілка `claude/010-mcp-5178d6` поверх `e98df4c` (етап 6).

| Перевірка | Результат |
|---|---|
| `dotnet test -p:ArvSkipWeb=true` | 1769 тестів: 1763 пройшли, 6 пропущено (Windows-only, `ARV_PERF_TEST`, частина web-тестів), 0 падінь |
| `ARV_PUBLISH_TEST=1 dotnet test` (AOT-публікація, 0 IL-попереджень — SC-005) | 1769 тестів: 1765 пройшли, 4 пропущено (Windows-only, `ARV_PERF_TEST`), 0 падінь |
| SC-001 через apphost (`McpDoneCriteriaTests`) | `submit` → `changes_requested` з тредом → `wait` → `reply` `fixed` → `submit` → `approved` → `wait` → `gate` (`open`) лише інструментами MCP; `arv gate --hook` пропускає `git add -A && git commit -m x`, HEAD = апрувнутий стан; у базі 2 раунди, тред `resolved`, коментар `agent` |
| SC-002 паритет (`McpParityTests`) | 13 станів × TOON/JSON: текст інструмента побайтово дорівнює stdout/stderr CLI |
| SC-003 межа (`McpToolsTests`) | рівно 6 інструментів; `set_verdict`, `close`, `init`, `approve`, `serve`, `mcp` → `-32602` без `.arv/`; `reply` завжди від `agent`; `--help`/`-x` у значеннях не стають опціями |
| SC-004 паралельність (`McpConcurrencyTests`) | під час `wait` (30 с) `ping` і `show` ≤ 1 с; скасований `wait` без відповіді; кінець stdin під час `wait` → код 0 ≤ 1 с (у процесі й apphost) |
| SC-006 (`McpPerformanceTests`, 50 рев'ю, Debug apphost) | `show` поточної гілки 60 мс, `show r_25` 7 мс, `reviews` 7 мс (межа 1 с) |
| FR-021 | у `src/Arv.Cli/Mcp/` немає `System.Net`, сокетів, портів, `Console.*`, `WriteLine` |

**Живий прогін Claude Code (T019) — не виконано повністю.** Підготовлено за сценарієм вище: тимчасовий
репозиторій з `arv init`, `arv serve` для нього, «людина» через REST UI (тред `blocking` +
`changes_requested`, потім `approved`), `claude -p` (Claude Code 2.1.331, `--model sonnet`) з
`--mcp-config` на тимчасовий файл і `--strict-mcp-config`, PATH з новим бінарником. Підтверджено:
Claude Code запустив `arv mcp`, сервер `arv` — `connected`, доступні всі шість інструментів
(`mcp__arv__submit`, `show`, `wait`, `reply`, `gate`, `reviews`). Далі прогін зупинився на
автентифікації CLI (`Failed to authenticate: this login reached its time limit`); власник вирішив його
пропустити (2026-12-06). Повний цикл SC-001 підтверджено тестом через apphost (рядок вище), не живим агентом.
