using Azure;

namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>
/// A file being read from blob storage, as Media's gateways hand it out (PP6.3): the SDK's download stream, whose reads can
/// fail partway with the provider's own exceptions, wrapped so they leave as <see cref="MediaStorageUnavailableException"/>
/// and no Azure type crosses the gateway (external.md). Cancellation the caller asked for leaves as it is; a try that
/// outlived the client's own timeout is the store's slowness. Read-only and forward-only.
/// </summary>
internal sealed class BlobReadStream(Stream inner) : Stream
{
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
        try
        {
            return await inner.ReadAsync(buffer, cancellationToken);
        }
        catch (RequestFailedException)
        {
            throw new MediaStorageUnavailableException();
        }
        catch (AggregateException failure) when (BlobStoreFailures.AreAll(failure))
        {
            throw new MediaStorageUnavailableException();
        }
        catch (IOException)
        {
            throw new MediaStorageUnavailableException();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MediaStorageUnavailableException();
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <summary>The Worker reads asynchronously only, so this is too.</summary>
    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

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
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return inner.DisposeAsync();
    }
}
