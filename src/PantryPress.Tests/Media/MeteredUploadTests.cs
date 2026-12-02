using System.Security.Cryptography;
using PantryPress.Domain.Modules.Media.Facades;

namespace PantryPress.Tests.Media;

// PP6.2: an upload's bytes as staging reads them. The size and hash are exactly the bytes handed on, head and rest together;
// the limit is met by the byte one past it, and the request is never asked for more than that byte, so the host's own
// ceiling (a mebibyte past the limit) is never what stops an upload.
public sealed class MeteredUploadTests
{
    [Fact]
    public async Task The_size_and_hash_are_exactly_the_bytes_handed_on()
    {
        var file = Bytes(100_000);
        using var rest = new MemoryStream(file, 16, file.Length - 16);
        await using var upload = new MeteredUpload(file.AsMemory(0, 16), rest, limit: 1_000_000);

        var copied = await CopyAsync(upload, bufferSize: 4096);

        Assert.Equal(file, copied);
        Assert.True(upload.Finished);
        Assert.False(upload.Exceeded);
        Assert.Equal(file.Length, upload.BytesRead);
        Assert.Equal(SHA256.HashData(file), upload.Sha256());
    }

    [Fact]
    public async Task A_file_exactly_at_the_limit_goes_through()
    {
        var file = Bytes(50_000);
        await using var upload = new MeteredUpload(file.AsMemory(0, 8), new MemoryStream(file, 8, file.Length - 8), limit: file.Length);

        Assert.Equal(file, await CopyAsync(upload, bufferSize: 7_000));
        Assert.Equal(SHA256.HashData(file), upload.Sha256());
    }

    [Fact]
    public async Task One_byte_past_the_limit_stops_it_and_every_read_after()
    {
        var file = Bytes(50_001);
        var rest = new CountingStream(new MemoryStream(file, 8, file.Length - 8));
        await using var upload = new MeteredUpload(file.AsMemory(0, 8), rest, limit: 50_000);

        await Assert.ThrowsAsync<PhotoTooLargeException>(() => CopyAsync(upload, bufferSize: 65_536));
        Assert.True(upload.Exceeded);
        Assert.False(upload.Finished);
        await Assert.ThrowsAsync<PhotoTooLargeException>(() => upload.ReadAsync(new byte[1]).AsTask());
        Assert.Throws<InvalidOperationException>(() => upload.Sha256());
    }

    // A body far larger than it said is read no further than the limit and one byte, however large the reader's buffer.
    [Fact]
    public async Task The_request_is_never_asked_for_more_than_one_byte_past_the_limit()
    {
        var file = Bytes(400_000);
        var rest = new CountingStream(new MemoryStream(file, 16, file.Length - 16));
        await using var upload = new MeteredUpload(file.AsMemory(0, 16), rest, limit: 100_000);

        await Assert.ThrowsAsync<PhotoTooLargeException>(() => CopyAsync(upload, bufferSize: 1_000_000));

        Assert.Equal(100_001 - 16, rest.MostAskedFor);
        Assert.Equal(100_001 - 16, rest.BytesRead);
    }

    // A head longer than the file is only the file: nothing more is asked for once the request ends.
    [Fact]
    public async Task A_file_shorter_than_its_head_is_the_head_alone()
    {
        var file = Bytes(10);
        await using var upload = new MeteredUpload(file, new MemoryStream(), limit: 100);

        Assert.Equal(file, await CopyAsync(upload, bufferSize: 3));
        Assert.Equal(10, upload.BytesRead);
    }

    // The server refuses synchronous reads of a request, so the upload never makes one.
    [Fact]
    public async Task It_is_read_asynchronously_only()
    {
        await using var upload = new MeteredUpload(Bytes(4), new MemoryStream(), limit: 100);

        Assert.Throws<NotSupportedException>(() => upload.Read(new byte[4], 0, 4));
        Assert.False(upload.CanSeek);
    }

    private static async Task<byte[]> CopyAsync(Stream upload, int bufferSize)
    {
        using var copy = new MemoryStream();
        var buffer = new byte[bufferSize];
        int read;
        while ((read = await upload.ReadAsync(buffer)) > 0)
        {
            copy.Write(buffer, 0, read);
        }

        return copy.ToArray();
    }

    private static byte[] Bytes(int count)
    {
        var bytes = new byte[count];
        new Random(count).NextBytes(bytes);
        return bytes;
    }

    private sealed class CountingStream(Stream inner) : Stream
    {
        public int MostAskedFor { get; private set; }

        public long BytesRead { get; private set; }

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
            MostAskedFor = Math.Max(MostAskedFor, buffer.Length);
            var read = await inner.ReadAsync(buffer, cancellationToken);
            BytesRead += read;
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
