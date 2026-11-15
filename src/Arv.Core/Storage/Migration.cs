namespace Arv.Core.Storage;

/// <summary>One forward-only schema step: running <paramref name="Script"/> on schema v<c>Version - 1</c> gives v<paramref name="Version"/>.</summary>
internal sealed record Migration(int Version, string Name, string Script);
