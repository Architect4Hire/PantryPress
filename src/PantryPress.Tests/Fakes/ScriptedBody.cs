namespace PantryPress.Tests.Fakes;

/// <summary>
/// A request body read only through <see cref="ReadAsync(Memory{byte}, CancellationToken)"/> - every other read, and every
/// copy, comes through it too - that hands over at most <c>chunk</c> bytes a read and lets a test act partway: before each
/// read, <c>beforeRead</c> sees how many bytes have gone and may wait, or throw. Not seekable and of no known length, so a
/// client sends it in chunks. (A <see cref="MemoryStream"/> subclass will not do: its copies and array reads bypass an
/// override of this one.)
/// </summary>
internal sealed class ScriptedBody(byte[] bytes, int chunk = 81_920, Func<long, CancellationToken, Task>? beforeRead = null) : Stream
{
    private long _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (beforeRead is not null)
        {
            await beforeRead(_position, cancellationToken);
        }

        // As a request body does: a caller gone away ends the read.
        cancellationToken.ThrowIfCancellationRequested();

        var count = (int)Math.Min(Math.Min(buffer.Length, chunk), bytes.Length - _position);
        bytes.AsMemory((int)_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
