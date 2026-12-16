# Quickstart: Lessons (007)

Перевірка критерію 007 (SC-001) вручну на AOT-бінарнику. **Лише в тимчасовому репозиторії**: збірка 007
мігрує `.arv/arv.db` до схеми v3, а глобальний `arv` (v2) у хуках будь-якого worktree таку базу не
відкриє і закриє гейт (research R-SCHEMA-1).

## Підготовка

```bash
cd <корінь worktree arv>
dotnet publish src/Arv.Cli -c Release -r osx-arm64 -o out/007
```

```bash
export ARV="$PWD/out/007/arv"
T=$(mktemp -d) && cd "$T" && git init -q -b main && git commit -q --allow-empty -m init
git switch -q -c feature && printf 'a\nb\n' > a.txt
```

## Сценарій

1. `"$ARV" submit -m "first"` → `r_1`, раунд 1. `"$ARV" serve` у другому терміналі; відкрити UI.
2. В UI на `a.txt:1` створити тред, натиснути «Lesson». (Або `curl` до REST: `POST /api/reviews/r_1/threads`,
   `PATCH /api/threads/t1 {"is_lesson": true}`.)
3. `"$ARV" show` → є `lessons[1]{thread,file,lines,note,body}` з `t1`, `next` згадує `arv lesson propose`.
4. `"$ARV" lesson propose t1 --title "Compare strings ordinally" -m "Pass StringComparison.Ordinal."` → код 0,
   `status: pending`; UI показує пропозицію без оновлення сторінки.
5. В UI «Approve» → `.arv/lessons/compare-strings-ordinally.md` з `count: 1` і одним походженням.
6. `"$ARV" lesson list` → `compare-strings-ordinally,1,…`.
7. Друге рев'ю на іншій гілці: `git switch -q -c feature2 main`, змінити файл, `submit` → `r_2`; тред t2
   позначити уроком.
8. `"$ARV" lesson propose t2 --repeats compare-strings-ordinally` → `kind: repeat`; в UI «Approve».
9. `"$ARV" lesson list` → `count` 2; файл має `count: 2` і два рядки походжень; нових файлів немає.
10. Відхилення: позначити ще один тред, запропонувати, «Reject» з приміткою → `show` показує тред знову з `note`.

## Фактичні результати

_Заповнюється у фазі «Завершення» (T027) фактичним виводом._

- Базова точка (T001, 2026-11-26, до змін 007): `dotnet test -p:ArvSkipWeb=true` — 1598 passed; `npm test` — 117 passed.

### Перевірка UI (T025, 2026-12-16, збірка 007, тимчасовий репозиторій, вбудований браузер)

- US1: позначка «Lesson» на треді → блок «Waiting for the agent…» з’являється без перезавантаження;
  `arv lesson propose t1 …` з CLI → пропозиція в картці треда за подією `lesson.updated`.
- US2: «Edit» → назву змінено → «Approve» → блок «Lesson · approved» з посиланням на урок; файл має
  виправлену назву. «Reject» з приміткою → «proposal rejected», примітку видно, «Write it yourself» доступна.
- US3: `arv lesson propose t2 --repeats …` → «This repeats <урок> — seen once so far»; «Approve» →
  «seen twice so far», `count: 2`, два походження.
- US5: «Write it yourself» на новому позначеному треді: порожня форма → «Give the lesson a title.»;
  назва й текст → «Approve» → урок затверджено одразу, автор «You». Вкладка «Repeat of a lesson» на
  іншому треді → вибір уроку → «Approve» → «seen 3 times so far».
- Зняття позначки з треда з очікуваною пропозицією → «Lesson · proposal withdrawn».
- US4: `/lessons` — уроки за лічильником, текст із переносами, походження; рядок з чужим `store_key`
  (дописаний руками) — без посилання; нечитабельний файл — у попередженні «Skipped…»; посилання з картки
  треда відкриває `/lessons#<id>` і підсвічує урок.

![Пропозиція агента, темна тема](screenshots/proposal-dark.jpg)
![Затверджений урок людини, світла тема](screenshots/approved-light.jpg)
![Сторінка /lessons, темна тема](screenshots/lessons-dark.jpg)
![Сторінка /lessons, світла тема, підсвічений урок](screenshots/lessons-light.jpg)
