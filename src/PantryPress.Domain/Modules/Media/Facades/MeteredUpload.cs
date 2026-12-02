using System.Security.Cryptography;

namespace PantryPress.Domain.Modules.Media.Facades;

/// <summary>
/// An upload's bytes as staging reads them (PP6.2): the first ones the type was decided from, then the rest of the request,
/// counted and hashed as they pass, so what the row says of the file - its size and SHA-256 - is exactly what was stored,
/// read once. It stops at the byte one past the limit, and never asks the request for more than that, so the host's own body
/// ceiling (a mebibyte past the limit) is never what stops an upload: this answers it, in plain words.
/// </summary>
internal sealed class MeteredUpload(ReadOnlyMemory<byte> head, Stream rest, long limit) : Stream
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private int _headRead;
    private byte[]? _sha256;

    /// <summary>How many bytes have been read so far; the file's size once <see cref="Finished"/>.</summary>
    public long BytesRead { get; private set; }

    /// <summary>The whole file has been read, and it was no larger than the limit.</summary>
    public bool Finished { get; private set; }

    /// <summary>More than the limit was sent. Every read from here throws.</summary>
    public bool Exceeded { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>The SHA-256 of every byte read. Only once the whole file has been: half a file has no hash worth keeping.</summary>
    public byte[] Sha256()
    {
        if (!Finished)
        {
            throw new InvalidOperationException("The upload has not been read to its end.");
        }

        return _sha256 ??= _hash.GetHashAndReset();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (Exceeded)
        {
            throw new PhotoTooLargeException();
        }

        if (buffer.IsEmpty || Finished)
        {
            return 0;
        }

        int read;
        if (_headRead < head.Length)
        {
            read = Math.Min(buffer.Length, head.Length - _headRead);
            head.Slice(_headRead, read).CopyTo(buffer);
            _headRead += read;
        }
        else
        {
            // At most one byte past the limit, which is all it takes to know.
            var allowed = (int)Math.Min(buffer.Length, limit + 1 - BytesRead);
            read = await rest.ReadAsync(buffer[..allowed], cancellationToken);
            if (read == 0)
            {
                Finished = true;
                return 0;
            }
        }

        BytesRead += read;
        if (BytesRead > limit)
        {
            Exceeded = true;
            throw new PhotoTooLargeException();
        }

        _hash.AppendData(buffer.Span[..read]);
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <summary>A request body is read asynchronously only (the server refuses synchronous reads), so this is too.</summary>
    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("An upload is read asynchronously.");

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hash.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// An upload went past its limit while it was read (PP6.2). Caught by the upload's facade, never let out. Not an
/// <see cref="IOException"/>, which a transport may take for a passing fault and try again.
/// </summary>
internal sealed class PhotoTooLargeException : Exception
{
    public PhotoTooLargeException()
        : base("The upload went past its limit.")
    {
    }
}
