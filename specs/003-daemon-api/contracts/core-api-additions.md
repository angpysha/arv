# Contract: додатки 003 до спільного коду `Arv.Core`

Усі зміни додаткові: наявні сигнатури й поведінка 002 не змінюються (FR-040). Рішення власника
OQ-2 і OQ-4 (контрольна точка 1). Буде відображено в
[002 contracts/core-api.md](../../002-review-core/contracts/core-api.md) і
[001 extension-points §4](../../001-foundation/contracts/extension-points.md).

## 1. `ReviewService`: читання для REST (OQ-4)

```csharp
namespace Arv.Core.Reviews;

public sealed record ReviewSummary(Review Review, Round LatestRound, int OpenThreads);

public sealed class ReviewService
{
    /// Усі рев'ю сховища, id спадно; LatestRound — раунд з найбільшим номером; OpenThreads —
    /// кількість тредів зі статусом open. Порожнє сховище — порожній список.
    public IReadOnlyList<ReviewSummary> List();

    /// Тред з коментарями за id (як у ReviewState.Threads). NotFound, якщо треда немає.
    public ThreadView GetThread(ThreadId id);
}
```

- Одне з'єднання, читання в одній транзакції, без git. Для 005/006 теж доступні.
- `List` — фіксована кількість запитів (не N+1).

## 2. `StoreChangeFeed`: виявлення змін для SSE (OQ-1, OQ-3)

```csharp
namespace Arv.Core.Reviews;

public enum StoreChangeKind { ReviewStatus, RoundCreated, VerdictChanged, ThreadUpdated, CommentCreated }

public sealed record StoreChange(
    StoreChangeKind Kind,
    ReviewId Review,
    int? Round,              // RoundCreated, VerdictChanged
    ThreadId? Thread,        // ThreadUpdated, CommentCreated
    long? Comment,           // CommentCreated
    ReviewStatus? ReviewStatus,  // ReviewStatus
    Verdict? Verdict,        // VerdictChanged
    ThreadStatus? ThreadStatus,  // ThreadUpdated
    bool? IsLesson);         // ThreadUpdated

public sealed class StoreChangeFeed : IDisposable
{
    /// Відкриває власне довге з'єднання і знімає початкові «водяні знаки».
    public StoreChangeFeed(ArvStore store);

    /// Якщо PRAGMA data_version не змінився з минулого виклику — порожній список без інших запитів.
    /// Інакше знімає водяні знаки в одній read-транзакції й повертає різницю в порядку
    /// ReviewStatus, RoundCreated, VerdictChanged, ThreadUpdated, CommentCreated (усередині — за id).
    public IReadOnlyList<StoreChange> Poll();

    public void Dispose();
}
```

- Водяні знаки: `max(round.id)`, `max(comment.id)`, `round.id → verdict`, `thread.id → (status,
  is_lesson)`, `review.id → status`. Нові рядки `round`/`comment` (id > попереднього максимуму)
  дають `RoundCreated`/`CommentCreated`; нові треди не дають `ThreadUpdated`; нові рев'ю не дають
  `ReviewStatus`; нові раунди не дають `VerdictChanged`.
- `data_version` змінюється лише від комітів **інших** з'єднань (зокрема інших процесів і інших
  з'єднань того самого процесу). Своїх записів у фіду немає.
- Не потокобезпечний; викликається з одного циклу опитування.

## 3. `ArvStore`: `.arv/.gitignore` (OQ-2)

- `GitignoreContent` стає `arv.db\narv.db-wal\narv.db-shm\ndaemon.*\n`.
- `ArvStore.Open`: якщо `.arv/.gitignore` немає — створюється з повним вмістом (як у 001). Якщо є —
  до нього дописуються рядки вмісту, яких у файлі немає (порівняння рядків ординальне, після
  обрізання `\r` і пробілів на краях). Наявні рядки й їхній порядок не змінюються. Якщо файл не
  закінчується `\n`, спершу дописується `\n`. Запис — дописуванням у кінець; гонка двох відкриттів
  може дати повтор рядка, що для git нешкідливо.
- Помилка запису в наявний `.gitignore` (лише для читання) не валить відкриття сховища: вона
  ігнорується, бо база працює і без неї.
- Для 006 (`arv init`): не переписувати `.arv/.gitignore` цілком.
