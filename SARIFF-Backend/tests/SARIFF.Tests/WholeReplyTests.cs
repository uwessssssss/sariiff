using System.Text.Json;
using Microsoft.AspNetCore.Http;
using SARIFF.API.Middleware;
using Xunit;

namespace SARIFF.Tests;

/// <summary>24 Dec 2026, move to .NET 10: a long reply must not be flushed piece by piece into the compressor.</summary>
public class WholeReplyTests
{
    private sealed class Counting : MemoryStream
    {
        public int Flushes;
        public override void Flush() => Flushes++;
        public override Task FlushAsync(CancellationToken cancellationToken) { Flushes++; return Task.CompletedTask; }
    }

    [Fact]
    public async Task A_long_reply_arrives_whole_with_no_flush_in_the_middle()
    {
        var lines = Enumerable.Range(0, 20_000).Select(i => new { Id = i, Text = "Deposit at the counter" }).ToList();
        var body = new Counting();
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = body;
        await new WholeReplyMiddleware(c => JsonSerializer.SerializeAsync(c.Response.BodyWriter, lines)).InvokeAsync(ctx);
        Assert.Equal(0, body.Flushes);
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(lines), body.ToArray());
        Assert.Same(body, ctx.Response.Body);
    }

    [Fact]
    public async Task An_error_still_hands_back_the_original_body()
    {
        var body = new Counting();
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = body;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new WholeReplyMiddleware(_ => throw new InvalidOperationException()).InvokeAsync(ctx));
        Assert.Same(body, ctx.Response.Body);
    }
}
