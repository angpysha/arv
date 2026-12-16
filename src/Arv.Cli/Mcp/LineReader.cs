namespace Arv.Cli.Mcp;

/// <summary>
/// Reads UTF-8 lines from a byte stream without decoding them. Accepts <c>\n</c> and <c>\r\n</c>, drops a
/// leading UTF-8 BOM, and never buffers more than <see cref="JsonRpc.MaxLineBytes"/> of one line: a longer
/// line is skipped up to its end and reported as oversized.
/// </summary>
internal sealed class LineReader
{
    private const int ChunkSize = 64 * 1024;

    private readonly Stream input;
    private readonly int maxLineBytes;
    private readonly byte[] chunk = new byte[ChunkSize];
    private int chunkStart;
    private int chunkEnd;
    private bool atStart = true;
    private bool endOfStream;

    public LineReader(Stream input, int maxLineBytes = JsonRpc.MaxLineBytes)
    {
        ArgumentNullException.ThrowIfNull(input);
        this.input = input;
        this.maxLineBytes = maxLineBytes;
    }

    /// <summary>
    /// The next line without its line ending, or <c>false</c> at the end of the stream. A final line without
    /// a line ending is returned too. <paramref name="oversized"/> is <c>true</c> (and <paramref name="line"/>
    /// empty) for a line longer than the limit.
    /// </summary>
    public bool TryReadLine(out ReadOnlyMemory<byte> line, out bool oversized)
    {
        var buffer = new MemoryStream();
        oversized = false;
        var sawAny = false;

        while (true)
        {
            if (chunkStart == chunkEnd)
            {
                if (endOfStream || !Fill())
                {
                    endOfStream = true;
                    if (!sawAny)
                    {
                        line = ReadOnlyMemory<byte>.Empty;
                        return false;
                    }

                    line = oversized ? ReadOnlyMemory<byte>.Empty : Trim(buffer);
                    return true;
                }
            }

            sawAny = true;
            var span = chunk.AsSpan(chunkStart, chunkEnd - chunkStart);
            var newline = span.IndexOf((byte)'\n');
            var take = newline < 0 ? span.Length : newline;

            if (!oversized)
            {
                if (buffer.Length + take > maxLineBytes + 1)
                {
                    // +1 allows the '\r' of a "\r\n" ending on a line of exactly the limit.
                    oversized = true;
                    buffer.SetLength(0);
                }
                else
                {
                    buffer.Write(span[..take]);
                }
            }

            chunkStart += newline < 0 ? take : take + 1;
            if (newline >= 0)
            {
                line = oversized ? ReadOnlyMemory<byte>.Empty : Trim(buffer);
                if (!oversized && line.Length > maxLineBytes)
                {
                    oversized = true;
                    line = ReadOnlyMemory<byte>.Empty;
                }

                return true;
            }
        }
    }

    private bool Fill()
    {
        chunkStart = 0;
        chunkEnd = input.Read(chunk, 0, chunk.Length);
        if (chunkEnd == 0)
        {
            return false;
        }

        if (atStart)
        {
            atStart = false;
            if (chunkEnd >= 3 && chunk[0] == 0xEF && chunk[1] == 0xBB && chunk[2] == 0xBF)
            {
                chunkStart = 3;
            }
        }

        return true;
    }

    private static ReadOnlyMemory<byte> Trim(MemoryStream buffer)
    {
        var bytes = new ReadOnlyMemory<byte>(buffer.GetBuffer(), 0, (int)buffer.Length);
        return bytes.Length > 0 && bytes.Span[^1] == (byte)'\r' ? bytes[..^1] : bytes;
    }
}
