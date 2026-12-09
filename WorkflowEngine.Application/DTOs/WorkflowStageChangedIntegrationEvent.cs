namespace Workflow.Application.DTOs;

public sealed class WorkflowStageChangedIntegrationEvent
{
    public required Guid EventId { get; init; }
    public required Guid WorkflowInstanceId { get; init; }
    public required string BusinessType { get; init; }
    public required string BusinessReference { get; init; }
    public required string CurrentNodeCode { get; init; }
    public required DateTimeOffset OccurredAtUtc { get; init; }
}
