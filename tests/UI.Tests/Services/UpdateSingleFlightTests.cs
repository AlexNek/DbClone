using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using NSubstitute;

namespace UI.Tests.Services;

public sealed class UpdateSingleFlightTests
{
    private readonly ILogger<UpdateService> _logger = Substitute.For<ILogger<UpdateService>>();

    [Fact]
    public async Task PendingOperationRejectsAndLogsSecondCallThenAllowsRetry()
    {
        var service = CreateService();
        var entered = Signal();
        var finish = Signal();
        var notifications = 0;
        service.InstallProgressChanged += (_, _) => notifications++;
        var first = service.InstallUpdate(async () =>
        {
            entered.SetResult();
            await finish.Task;
        });

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var ignoredCalls = 0;
            await service.InstallUpdate(() =>
            {
                ignoredCalls++;
                return Task.CompletedTask;
            });
            Assert.Equal(0, ignoredCalls);
            Assert.Equal(1, notifications);
            Assert.False(first.IsCompleted);
            Assert.Contains(_logger.ReceivedCalls(), call =>
                call.GetMethodInfo().Name == "Log" &&
                call.GetArguments()[2]?.ToString()?.Contains("ignored", StringComparison.Ordinal) == true);
        }
        finally
        {
            finish.TrySetResult();
            await first.WaitAsync(TimeSpan.FromSeconds(10));
        }

        await AssertRetryRuns(service);
        Assert.Equal(2, notifications);
    }

    [Fact]
    public async Task AsynchronousFailureReleasesGateForImmediateRetry()
    {
        var service = CreateService();
        var entered = Signal();
        var finish = Signal();
        var failure = new InvalidOperationException("fictional async failure");
        var first = service.InstallUpdate(async () =>
        {
            entered.SetResult();
            await finish.Task;
            throw failure;
        });

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            finish.TrySetResult();
        }
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => first));
        await AssertRetryRuns(service);
    }

    [Fact]
    public async Task SynchronousOperationFailureReleasesGate()
    {
        var service = CreateService();
        var failure = new InvalidOperationException("fictional synchronous failure");
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.InstallUpdate(() => throw failure)));
        await AssertRetryRuns(service);
    }

    [Fact]
    public async Task SynchronousDownloadingNotificationFailureReleasesGateWithoutStartingOperation()
    {
        var service = CreateService();
        var failure = new InvalidOperationException("fictional notification failure");
        EventHandler<InstallProgressEventArgs> handler = (_, _) => throw failure;
        service.InstallProgressChanged += handler;
        var started = false;

        Action install = () => service.InstallUpdate(() =>
        {
            started = true;
            return Task.CompletedTask;
        });
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(install));
        Assert.False(started);
        service.InstallProgressChanged -= handler;
        await AssertRetryRuns(service);
    }

    [Fact]
    public async Task ReentrantCallFromDownloadingNotificationIsIgnored()
    {
        var service = CreateService();
        var notifications = 0;
        var reentrantCalls = 0;
        service.InstallProgressChanged += (_, args) =>
        {
            Assert.Equal(InstallProgressState.Downloading, args.State);
            if (++notifications == 1)
                _ = service.InstallUpdate(() =>
                {
                    reentrantCalls++;
                    return Task.CompletedTask;
                });
        };

        await service.InstallUpdate(() => Task.CompletedTask);
        Assert.Equal(1, notifications);
        Assert.Equal(0, reentrantCalls);
    }

    private UpdateService CreateService()
    {
        var configuration = Substitute.For<IConfiguration>();
        configuration["Update:Url"].Returns("https://test.example.com/unused-feed");
        return new UpdateService(_logger, configuration);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task AssertRetryRuns(UpdateService service)
    {
        var calls = 0;
        await service.InstallUpdate(() =>
        {
            calls++;
            return Task.CompletedTask;
        });
        Assert.Equal(1, calls);
    }
}
