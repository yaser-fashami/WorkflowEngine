using Workflow.Application.DTOs;

namespace Workflow.Application.Abstractions;

public interface IWorkflowActionExecutionRepository
{
    Task<WorkflowActionExecutionReplay?> GetAsync(
        Guid workflowInstanceId,
        Guid actionRequestId,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        Guid workflowInstanceId,
        Guid actionRequestId,
        Guid taskId,
        string action,
        Guid actorUserId,
        string payloadFingerprint,
        string resultJson,
        CancellationToken cancellationToken = default);
}
