namespace SARIFF.API.Middleware;

/// <summary>
/// Since .NET 10 a JSON reply is flushed every few kilobytes while it is written. Behind response
/// compression every flush ends a compressed block, so a four-year till statement (37 MB of JSON)
/// left in 10,000 pieces, compressed badly and took the reader twice as long (stress test, 24 Dec
/// 2026). Here the flushes in the middle of a reply are skipped: the bytes still go to the
/// compressor as they are written, and it sends a block when the block is full.
/// Must run directly inside response compression.
/// </summary>
public sealed class WholeReplyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var body = context.Response.Body;
        context.Response.Body = new Unflushed(body);
        try { await next(context); }
        finally { context.Response.Body = body; }
    }

    private sealed class Unflushed(Stream inner) : Stream
    {
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.WriteAsync(buffer, offset, count, cancellationToken);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => inner.WriteAsync(buffer, cancellationToken);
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
