using WorkflowEngine.API.BackgroundServices;
using Xunit;

namespace WorkflowEngine.API.Tests;

public sealed class WorkflowOutboxDispatcherRoutingTests
{
    [Theory]
    [InlineData("workflow.completed.v1", "https://sinahrm.example/api/v1/integrations/workflow/completed")]
    [InlineData("workflow.rejected.v1", "https://sinahrm.example/api/v1/integrations/workflow/rejected")]
    [InlineData("workflow.stage-changed.v1", "https://sinahrm.example/api/v1/integrations/workflow/stage-changed")]
    public void ResolveCallbackUri_RoutesSupportedEventTypes(string eventType, string expected)
    {
        var callback = new Uri("https://sinahrm.example/api/v1/integrations/workflow/completed");

        var actual = WorkflowOutboxDispatcherHostedService.ResolveCallbackUri(callback, eventType);

        Assert.Equal(new Uri(expected), actual);
    }

    [Fact]
    public void ResolveCallbackUri_RejectsBaseUrlWithoutCompletedSuffix()
    {
        var callback = new Uri("https://sinahrm.example/api/v1/integrations/workflow");

        Assert.Throws<InvalidOperationException>(() =>
            WorkflowOutboxDispatcherHostedService.ResolveCallbackUri(callback, "workflow.stage-changed.v1"));
    }

    [Fact]
    public void ResolveCallbackUri_RejectsUnsupportedEventType()
    {
        var callback = new Uri("https://sinahrm.example/api/v1/integrations/workflow/completed");

        Assert.Throws<InvalidOperationException>(() =>
            WorkflowOutboxDispatcherHostedService.ResolveCallbackUri(callback, "workflow.unknown.v1"));
    }
}
