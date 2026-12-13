namespace Workflow.Api.Contracts;

/// <summary>
/// Request to execute an action on a pending task in a workflow instance.
/// </summary>
public sealed class ExecuteWorkflowActionRequest
{
    /// <summary>Stable client-generated identifier used to make this action request idempotent.</summary>
    public required Guid ActionRequestId { get; init; }

    /// <summary>Identifier of the task on which the action is executed.</summary>
    public required Guid TaskId { get; init; }

    /// <summary>Business action to execute, as defined by the workflow transition.</summary>
    public required string Action { get; init; }

    /// <summary>Stable identifier of the human actor authenticated by SinaHRM.</summary>
    public required Guid ActorUserId { get; init; }
}
