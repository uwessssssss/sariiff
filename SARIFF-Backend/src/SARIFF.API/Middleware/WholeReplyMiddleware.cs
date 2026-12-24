using System.Buffers;

namespace SARIFF.API.Middleware;

/// <summary>
/// Since .NET 10 a JSON reply is written in 4 KB pieces. The fast compression levels finish a block
/// for each piece they are given, so a four-year till statement (36 MB of JSON) left in 10,000
/// blocks, compressed badly and took the reader twice as long (stress test, 24 Dec 2026). Here
/// the pieces are gathered into 64 KB blocks before they reach the compressor.
/// Must run directly inside response compression.
/// </summary>
public sealed class WholeReplyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var body = context.Response.Body;
        await using var blocks = new Blocks(body);
        context.Response.Body = blocks;
        try
        {
            await next(context);
            try { await blocks.SendRestAsync(context.RequestAborted); }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }   // they closed the page: not an error
        }
        // After an error the unsent part is dropped: the error reply is written to the original body.
        finally { context.Response.Body = body; }
    }

    private sealed class Blocks(Stream inner) : Stream
    {
        private const int Size = 64 * 1024;
        private byte[]? _block;
        private int _used;

        public async ValueTask SendRestAsync(CancellationToken ct)
        {
            if (_used == 0) return;
            var n = _used;
            _used = 0;
            await inner.WriteAsync(_block.AsMemory(0, n), ct);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (buffer.Length > 0)
            {
                if (_used == 0 && buffer.Length >= Size) { await inner.WriteAsync(buffer, cancellationToken); return; }
                _block ??= ArrayPool<byte>.Shared.Rent(Size);
                var n = Math.Min(Size - _used, buffer.Length);
                buffer[..n].CopyTo(_block.AsMemory(_used));
                _used += n;
                buffer = buffer[n..];
                if (_used == Size) await SendRestAsync(cancellationToken);
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException("Replies are written asynchronously.");

        // Flushes in the middle of a reply would cut a block short; the rest goes out at the end.
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override ValueTask DisposeAsync()
        {
            if (_block is { } b) { _block = null; ArrayPool<byte>.Shared.Return(b, clearArray: true); }
            return base.DisposeAsync();
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
