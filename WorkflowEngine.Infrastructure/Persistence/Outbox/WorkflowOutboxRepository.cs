using System.Text.Json;
using Workflow.Application.Abstractions;
using Workflow.Application.DTOs;
using Workflow.Infrastructure.Persistence;
using Workflow.Infrastructure.Persistence.Entities;

namespace Workflow.Infrastructure.Persistence.Outbox;

public sealed class WorkflowOutboxRepository : IWorkflowOutbox
{
    private const string WorkflowCompletedEventType = "workflow.completed.v1";
    private const string WorkflowRejectedEventType = "workflow.rejected.v1";
    private const string WorkflowStageChangedEventType = "workflow.stage-changed.v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly WorkflowDbContext _dbContext;

    public WorkflowOutboxRepository(WorkflowDbContext dbContext) => _dbContext = dbContext;

    public async Task AddAsync(WorkflowCompletedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var payload = JsonSerializer.Serialize(integrationEvent, JsonOptions);
        var message = OutboxMessage.Create(integrationEvent.EventId, WorkflowCompletedEventType,
            payload, integrationEvent.CompletedAtUtc);
        await _dbContext.OutboxMessages.AddAsync(message, cancellationToken);
    }

    public async Task AddAsync(WorkflowRejectedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (integrationEvent.RejectedByUserId == Guid.Empty)
            throw new ArgumentException("RejectedByUserId is required.", nameof(integrationEvent));

        var payload = JsonSerializer.Serialize(integrationEvent, JsonOptions);
        var message = OutboxMessage.Create(integrationEvent.EventId, WorkflowRejectedEventType,
            payload, integrationEvent.RejectedAtUtc);
        await _dbContext.OutboxMessages.AddAsync(message, cancellationToken);
    }
    
    public async Task AddAsync(WorkflowStageChangedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        if (integrationEvent.WorkflowInstanceId == Guid.Empty)
            throw new ArgumentException("WorkflowInstanceId is required.", nameof(integrationEvent));
        ArgumentException.ThrowIfNullOrWhiteSpace(integrationEvent.CurrentNodeCode);
        var payload = JsonSerializer.Serialize(integrationEvent, JsonOptions);
        var message = OutboxMessage.Create(integrationEvent.EventId, WorkflowStageChangedEventType,
            payload, integrationEvent.OccurredAtUtc);
        await _dbContext.OutboxMessages.AddAsync(message, cancellationToken);
    }
}