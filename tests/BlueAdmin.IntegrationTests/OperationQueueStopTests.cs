using BlueAdmin.Infrastructure.Operations;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class OperationQueueStopTests(BlueAdminFixture fx)
{
    /// <summary>A normal stop is not a failure: otherwise every restart logs "BackgroundService failed" as fatal.</summary>
    [Fact]
    public async Task Stopping_the_app_ends_the_operation_queue_quietly()
    {
        using var queue = new OperationQueue(fx.App.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<OperationQueue>.Instance);
        await queue.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        queue.ExecuteTask!.IsCompleted.Should().BeFalse("it waits for work");
        await queue.StopAsync(CancellationToken.None);
        queue.ExecuteTask.Status.Should().Be(TaskStatus.RanToCompletion);
    }
}
