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

_Заповнюється під час реалізації._
