using System.Text.Json;
using Microsoft.AspNetCore.Http;
using SARIFF.API.Middleware;
using Xunit;

namespace SARIFF.Tests;

/// <summary>24 Dec 2026, move to .NET 10: a long reply must reach the compressor in big blocks, not 4 KB pieces.</summary>
public class WholeReplyTests
{
    private sealed class Counting : MemoryStream
    {
        public int Writes;
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Writes++; Write(buffer.Span); return ValueTask.CompletedTask; }
    }

    [Fact]
    public async Task A_long_reply_arrives_whole_and_in_big_blocks()
    {
        var lines = Enumerable.Range(0, 20_000).Select(i => new { Id = i, Text = "Deposit at the counter" }).ToList();
        var body = new Counting();
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = body;
        await new WholeReplyMiddleware(c => JsonSerializer.SerializeAsync(c.Response.BodyWriter, lines)).InvokeAsync(ctx);
        var whole = JsonSerializer.SerializeToUtf8Bytes(lines);
        Assert.Equal(whole, body.ToArray());
        Assert.InRange(body.Writes, 1, whole.Length / (64 * 1024) + 1);
        Assert.Same(body, ctx.Response.Body);
    }

    [Fact]
    public async Task An_error_still_hands_back_the_original_body()
    {
        var body = new Counting();
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = body;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new WholeReplyMiddleware(async c => { await c.Response.WriteAsync("half a reply"); throw new InvalidOperationException(); }).InvokeAsync(ctx));
        Assert.Empty(body.ToArray());   // the error reply isn't glued onto half of the other one
        Assert.Same(body, ctx.Response.Body);
    }

    [Fact]
    public async Task Someone_leaving_before_the_reply_is_sent_is_not_an_error()
    {
        using var left = new CancellationTokenSource();
        var ctx = new DefaultHttpContext { RequestAborted = left.Token };
        ctx.Response.Body = new Counting();
        await new WholeReplyMiddleware(async c => { await c.Response.WriteAsync("{}", CancellationToken.None); left.Cancel(); }).InvokeAsync(ctx);
    }
}
