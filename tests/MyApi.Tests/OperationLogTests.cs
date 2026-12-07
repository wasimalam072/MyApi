using System.Net;
using Microsoft.Extensions.Logging;
using MyApi.Application.Common;
using MyApi.Application.Common.Logging;

namespace MyApi.Tests;

public sealed class OperationLogTests
{
    [Fact]
    public async Task Finish_waits_for_awaited_work_and_the_implementations_finally_block()
    {
        var logger = new CollectingLogger<OperationLogTests>();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = OperationLog.RunAsync(logger, "Example.ReadAsync", async () =>
        {
            try { return await release.Task; }
            finally { logger.LogInformation("Body cleanup completed"); }
        });
        Assert.Equal("OperationStarted", Assert.Single(logger.Entries).Event);
        release.SetResult(42);
        Assert.Equal(42, await pending);
        var events = logger.Entries.ToArray();
        Assert.Equal("Body cleanup completed", events[1].Message);
        Assert.Equal("OperationFinished", events[2].Event);
        Assert.Equal("Completed", events[2].Properties["Outcome"]);
        Assert.True((double)events[2].Properties["ElapsedMs"]! >= 0);
        Assert.Equal(events[0].Properties["OperationId"], events[2].Properties["OperationId"]);
        logger.LogInformation("Outside operation");
        Assert.False(logger.Entries.Last().Properties.ContainsKey("OperationId"));
    }

    [Fact]
    public async Task Failure_preserves_the_original_exception_and_finishes_after_cleanup()
    {
        var logger = new CollectingLogger<OperationLogTests>();
        var failure = new InvalidOperationException("Test failure");
        bool cleanedUp = false;
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => OperationLog.RunAsync(logger, "Example.FailAsync", async () =>
        {
            try { await Task.Yield(); throw failure; }
            finally { cleanedUp = true; }
        }));
        Assert.Same(failure, thrown);
        Assert.True(cleanedUp);
        Assert.Equal("Faulted", logger.Entries.Last().Properties["Outcome"]);
        Assert.Single(logger.Entries, entry => entry.Event == "OperationFinished");
        Assert.Single(logger.Entries, entry => entry.Event == "OperationFaulted");
        Assert.All(logger.Entries, entry => Assert.Null(entry.Exception));
    }

    [Theory]
    [InlineData(true, "Cancelled")]
    [InlineData(false, "Faulted")]
    public async Task Caller_cancellation_is_distinguished_from_an_unrequested_timeout(bool cancelled, string outcome)
    {
        var logger = new CollectingLogger<OperationLogTests>();
        using var source = new CancellationTokenSource();
        var failure = new OperationCanceledException(source.Token);
        var thrown = await Assert.ThrowsAsync<OperationCanceledException>(() => OperationLog.RunAsync(logger, "Example.CancelAsync", () =>
        {
            if (cancelled) source.Cancel();
            return Task.FromException(failure);
        }, source.Token));
        Assert.Same(failure, thrown);
        Assert.Equal(outcome, logger.Entries.Last().Properties["Outcome"]);
        Assert.Single(logger.Entries, entry => entry.Event == "OperationFinished");
        Assert.Equal(!cancelled, logger.Entries.Any(entry => entry.Level == LogLevel.Error));
    }

    [Fact]
    public async Task Business_rejections_record_status_without_logging_response_data()
    {
        var logger = new CollectingLogger<OperationLogTests>();
        var rejected = ApiResponse<object>.CreateFailure(401, "private-response-text", "PRIVATE_CODE");
        var returned = await OperationLog.RunApiAsync(logger, "Example.LoginAsync", () => Task.FromResult(rejected));
        Assert.Same(rejected, returned);
        var finish = logger.Entries.Last();
        Assert.Equal("Rejected", finish.Properties["Outcome"]);
        Assert.Equal(401, finish.Properties["StatusCode"]);
        Assert.Equal(LogLevel.Warning, finish.Level);
        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("private-response-text") || entry.Message.Contains("PRIVATE_CODE"));
    }

    [Fact]
    public async Task Http_rejections_are_rethrown_without_being_logged_as_unexpected_faults()
    {
        var logger = new CollectingLogger<OperationLogTests>();
        var failure = new HttpRequestException("Throttled", null, HttpStatusCode.TooManyRequests);
        Assert.Same(failure, await Assert.ThrowsAsync<HttpRequestException>(() => OperationLog.RunAsync(logger,
            "Example.RefreshAsync", () => Task.FromException(failure), includeException: true)));
        Assert.Equal("Rejected", logger.Entries.Last().Properties["Outcome"]);
        Assert.Equal(429, logger.Entries.Last().Properties["StatusCode"]);
        Assert.DoesNotContain(logger.Entries, entry => entry.Event == "OperationFaulted");
    }

    [Fact]
    public async Task Concurrent_children_share_correlation_but_keep_distinct_operation_scopes()
    {
        var logger = new CollectingLogger<OperationLogTests>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await OperationLog.RunAsync(logger, "Parent", async () =>
        {
            var first = OperationLog.RunAsync(logger, "First", () => release.Task);
            var second = OperationLog.RunAsync(logger, "Second", () => release.Task);
            release.SetResult();
            await Task.WhenAll(first, second);
        });
        await OperationLog.RunAsync(logger, "Independent", () => Task.CompletedTask);
        var starts = logger.Entries.Where(entry => entry.Event == "OperationStarted").ToDictionary(entry => (string)entry.Properties["Operation"]!);
        var parent = starts["Parent"];
        foreach (string name in new[] { "First", "Second" })
        {
            var child = starts[name];
            Assert.Equal(parent.Properties["OperationId"], child.Properties["ParentOperationId"]);
            Assert.Equal(parent.Properties["CorrelationId"], child.Properties["CorrelationId"]);
            var finish = Assert.Single(logger.Entries, entry => entry.Event == "OperationFinished" && Equals(entry.Properties["Operation"], name));
            Assert.Equal(child.Properties["OperationId"], finish.Properties["OperationId"]);
        }
        Assert.NotEqual(starts["First"].Properties["OperationId"], starts["Second"].Properties["OperationId"]);
        Assert.Null(starts["Independent"].Properties["ParentOperationId"]);
        Assert.NotEqual(parent.Properties["CorrelationId"], starts["Independent"].Properties["CorrelationId"]);
    }

    [Fact]
    public void Sync_failure_is_rethrown_and_manual_disposal_is_idempotent()
    {
        var logger = new CollectingLogger<OperationLogTests>();
        var failure = new InvalidOperationException("Test failure");
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            OperationLog.Run<int>(logger, "Example.Sync", () => throw failure)));
        Assert.Equal("Faulted", logger.Entries.Last().Properties["Outcome"]);
        var manual = OperationLog.Start(logger, "Manual");
        manual.Complete();
        manual.Dispose();
        manual.Dispose();
        Assert.Single(logger.Entries, entry => entry.Event == "OperationFinished" && Equals(entry.Properties["Operation"], "Manual"));
    }
}
