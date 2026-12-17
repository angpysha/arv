using System.Text.Json.Serialization;

namespace Arv.Cli.Daemon.Api;

/// <summary>
/// Source-generated JSON for the daemon (research R-JSON-1): snake_case keys, nulls written,
/// unknown request keys rejected, nullable annotations and required constructor parameters
/// enforced on read. Always used directly (<c>ApiJsonContext.Default.X</c>); the global HTTP JSON
/// options are not involved, because a resolver inserted there ignores these options.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(ReviewListDto))]
[JsonSerializable(typeof(ReviewStateDto))]
[JsonSerializable(typeof(ThreadDto))]
[JsonSerializable(typeof(LessonListDto))]
[JsonSerializable(typeof(CommentDto))]
[JsonSerializable(typeof(DiffDto))]
[JsonSerializable(typeof(FileContentDto))]
[JsonSerializable(typeof(ErrorDto))]
[JsonSerializable(typeof(CreateThreadRequest))]
[JsonSerializable(typeof(CreateCommentRequest))]
[JsonSerializable(typeof(VerdictRequest))]
[JsonSerializable(typeof(ApproveLessonRequest))]
[JsonSerializable(typeof(RejectLessonRequest))]
[JsonSerializable(typeof(AuthorLessonRequest))]
[JsonSerializable(typeof(DaemonInfoDto))]
[JsonSerializable(typeof(StartRecordDto))]
[JsonSerializable(typeof(RoundCreatedEvent))]
[JsonSerializable(typeof(CommentCreatedEvent))]
[JsonSerializable(typeof(VerdictChangedEvent))]
[JsonSerializable(typeof(ThreadUpdatedEvent))]
[JsonSerializable(typeof(ReviewUpdatedEvent))]
[JsonSerializable(typeof(LessonUpdatedEvent))]
internal sealed partial class ApiJsonContext : JsonSerializerContext;
