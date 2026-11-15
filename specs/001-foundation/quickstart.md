# Quickstart: перевірка спеки 001

Сценарії, що доводять критерій готовності з `docs/plan.md` (розділ 5) і критерії успіху спеки.
Команди — з кореня репозиторію.

## Передумови

- .NET SDK 11.0.100 (`dotnet --list-sdks`), на macOS — Xcode command line tools.
- Node 24 і npm (для збірки `web/` під час публікації).
- `git` у `PATH`.

## 1. Збірка і тести без фронта

```bash
dotnet build Arv.slnx -p:ArvSkipWeb=true
dotnet test -p:ArvSkipWeb=true
```

Очікування: 0 попереджень, усі тести зелені; `PublishTests` позначені як inconclusive.

## 2. AOT-публікація без попереджень (критерій 2)

```bash
dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out 2>&1 | tee publish.log
grep -cE 'IL[0-9]{4}' publish.log   # очікується 0
```

Очікування: код 0; у `out/` рівно один файл — виконуваний `arv`; `web/` зібрано автоматично. На Windows: `-r win-x64`, файл `arv.exe`.

## 3. `arv --version` з AOT-бінарника (критерій 1)

```bash
mkdir -p /tmp/arv-empty && cp out/arv /tmp/arv-empty/ && cd /tmp/arv-empty && ./arv --version; echo "exit=$?"
```

Очікування: `arv 0.1.0+<7 символів SHA>`, `exit=0`, менш ніж за 100 мс; працює поза
git-репозиторієм і без файлів поруч.

## 4. Довідка і помилки

```bash
./out/arv --help; echo "exit=$?"     # перелік команд, exit=0
./out/arv foo; echo "exit=$?"        # stderr: arv: unknown command 'foo'..., exit=1
./out/arv --format xml; echo "exit=$?"   # stderr: invalid --format, exit=1
```

Формати повідомлень — [contracts/cli.md](contracts/cli.md).

## 5. Порожня база (критерій 3)

Створення бази перевіряється тестами `Arv.Core.Tests` (у 001 ще немає команди CLI, що відкриває
сховище):

```bash
dotnet test tests/Arv.Core.Tests -p:ArvSkipWeb=true
```

Очікування: `StoreOpenTests` створює в тимчасовому репозиторії `.arv/arv.db` і `.arv/.gitignore`
з підтеки; `SchemaTests` бачить чотири STRICT-таблиці з [data-model.md](data-model.md) і
`user_version = 1`; `MigratorTests` покриває новіший `user_version`, збій посеред міграції і
пошкоджений файл; `ConcurrencyTests` — 10 одночасних відкриттів.

## 6. Повний прогін з публікацією (як у CI)

```bash
ARV_PUBLISH_TEST=1 dotnet test
```

Очікування: `PublishTests` публікує бінарник у тимчасову теку, перевіряє 0 `IL[0-9]{4}`, один
файл і `--version` з порожньої теки.

## 7. Вкладена вебчастина

`EmbeddedWebTests` (у прогоні без `ArvSkipWeb`) читають `index.html` з ресурсів збірки `arv` і
порівнюють з `web/dist/index.html`; неіснуючий шлях повертає `false`.

## 8. CI

Після появи GitHub remote кожен push запускає `.github/workflows/ci.yml` на `macos-26` і
`windows-2025`: publish → перевірка IL-попереджень → `arv --version` → `ARV_PUBLISH_TEST=1
dotnet test`. Обидві гілки матриці мають бути зеленими.

## Фактичні результати (macOS arm64, 2026-11-15)

| Перевірка | Результат |
|---|---|
| `dotnet publish -r osx-arm64` | код 0, 0 збігів `IL[0-9]{4}`, 0 MSBuild-попереджень |
| Вміст `out/` | лише `arv` (2 080 176 байт, ≈ 2,0 МБ, з вкладеним `web/dist`) |
| `arv --version` з порожньої теки | `arv 0.1.0+dace10c`, медіана ≈ 5 мс (поріг 100 мс) |
| `arv --help`, `arv foo` | за [contracts/cli.md](contracts/cli.md); `foo` → код 1 |
| `ARV_PUBLISH_TEST=1 dotnet test` | 136/136 зелених (82 Core + 54 Cli) |
| Інкрементальність web | повторна збірка не запускає npm; зламаний TS → publish код 1 без бінарника |
| Windows x64 | не перевірено: потребує GitHub remote для CI |
