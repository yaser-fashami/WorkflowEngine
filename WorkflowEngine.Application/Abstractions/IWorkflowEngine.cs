using Workflow.Application.Commands;
using Workflow.Application.DTOs;
using Workflow.Domain.Entities;

namespace Workflow.Application.Abstractions;

public interface IWorkflowEngine
{
    Task<WorkflowInstanceDto> StartAsync(
        StartWorkflowCommand command,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyCollection<WorkflowTaskDto>> GetTasksAsync(
        Guid workflowInstanceId,
        CancellationToken cancellationToken = default);

    Task<AuthorizationCheckDto> CheckAuthorizationAsync(
        Guid workflowInstanceId,
        Guid taskId,
        string action,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<WorkflowInstanceDto> ExecuteActionAsync(
        ExecuteWorkflowActionCommand command,
        CancellationToken cancellationToken = default);
}
