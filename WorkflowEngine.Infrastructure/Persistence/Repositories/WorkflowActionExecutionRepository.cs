using Microsoft.EntityFrameworkCore;
using Workflow.Application.Abstractions;
using Workflow.Application.DTOs;
using Workflow.Infrastructure.Persistence.Entities;

namespace Workflow.Infrastructure.Persistence.Repositories;

public sealed class WorkflowActionExecutionRepository : IWorkflowActionExecutionRepository
{
    private readonly WorkflowDbContext _dbContext;

    public WorkflowActionExecutionRepository(WorkflowDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<WorkflowActionExecutionReplay?> GetAsync(
        Guid workflowInstanceId,
        Guid actionRequestId,
        CancellationToken cancellationToken = default)
    {
        var execution = await _dbContext.Set<WorkflowActionExecution>()
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.WorkflowInstanceId == workflowInstanceId &&
                     x.ActionRequestId == actionRequestId,
                cancellationToken);

        return execution is null
            ? null
            : new WorkflowActionExecutionReplay(
                execution.PayloadFingerprint,
                execution.ResultJson);
    }

    public Task AddAsync(
        Guid workflowInstanceId,
        Guid actionRequestId,
        Guid taskId,
        string action,
        Guid actorUserId,
        string payloadFingerprint,
        string resultJson,
        CancellationToken cancellationToken = default)
    {
        _dbContext.Set<WorkflowActionExecution>().Add(new WorkflowActionExecution
        {
            WorkflowInstanceId = workflowInstanceId,
            ActionRequestId = actionRequestId,
            TaskId = taskId,
            Action = action,
            ActorUserId = actorUserId,
            PayloadFingerprint = payloadFingerprint,
            ResultJson = resultJson,
            CreatedAtUtc = DateTimeOffset.UtcNow
        });

        return Task.CompletedTask;
    }
}
