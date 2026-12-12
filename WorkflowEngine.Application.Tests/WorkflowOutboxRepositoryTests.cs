using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Workflow.Application.DTOs;
using Workflow.Infrastructure.Persistence;
using Workflow.Infrastructure.Persistence.Outbox;
using Xunit;

namespace WorkflowEngine.Application.Tests;

public sealed class WorkflowOutboxRepositoryTests
{
    [Fact]
    public async Task AddAsync_PersistsWorkflowRejectedEventPayloadWithoutDocumentMetadata()
    {
        var options = new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new WorkflowDbContext(options);
        var repository = new WorkflowOutboxRepository(dbContext);
        var integrationEvent = new WorkflowRejectedIntegrationEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            RejectedAtUtc = DateTimeOffset.UtcNow,
            RejectedByUserId = Guid.NewGuid()
        };

        await repository.AddAsync(integrationEvent, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        var message = await dbContext.OutboxMessages.SingleAsync();
        Assert.Equal(integrationEvent.EventId, message.EventId);
        Assert.Equal("workflow.rejected.v1", message.EventType);

        using var payload = JsonDocument.Parse(message.Payload);
        Assert.Equal(integrationEvent.WorkflowInstanceId, payload.RootElement.GetProperty("workflowInstanceId").GetGuid());
        Assert.Equal(integrationEvent.RejectedByUserId, payload.RootElement.GetProperty("rejectedByUserId").GetGuid());
        Assert.False(payload.RootElement.TryGetProperty("documentId", out _));
        Assert.False(payload.RootElement.TryGetProperty("documentVersion", out _));
        Assert.False(payload.RootElement.TryGetProperty("documentHash", out _));
    }

    [Fact]
    public async Task AddAsync_PersistsWorkflowCompletedEventPayload()
    {
        var options = new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new WorkflowDbContext(options);
        var repository = new WorkflowOutboxRepository(dbContext);
        var integrationEvent = new WorkflowCompletedIntegrationEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "contract-123",
            CompletedAtUtc = DateTimeOffset.UtcNow,
            DocumentId = "document-123",
            DocumentVersion = "v3",
            DocumentHash = "sha256:example"
        };

        await repository.AddAsync(integrationEvent, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        var message = await dbContext.OutboxMessages.SingleAsync();
        Assert.Equal(integrationEvent.EventId, message.EventId);
        Assert.Equal("workflow.completed.v1", message.EventType);
        Assert.Equal(0, message.AttemptCount);
        Assert.Equal(0, (int)message.Status);

        using var payload = JsonDocument.Parse(message.Payload);
        Assert.Equal(
            integrationEvent.WorkflowInstanceId,
            payload.RootElement.GetProperty("workflowInstanceId").GetGuid());
        Assert.Equal(
            integrationEvent.DocumentHash,
            payload.RootElement.GetProperty("documentHash").GetString());
    }

    [Fact]
    public async Task AddAsync_PersistsWorkflowStageChangedEventPayload()
    {
        var options = new DbContextOptionsBuilder<WorkflowDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new WorkflowDbContext(options);
        var repository = new WorkflowOutboxRepository(dbContext);
        var integrationEvent = new WorkflowStageChangedIntegrationEvent
        {
            EventId = Guid.NewGuid(),
            WorkflowInstanceId = Guid.NewGuid(),
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CurrentNodeCode = "SIGN",
            OccurredAtUtc = DateTimeOffset.UtcNow
        };

        await repository.AddAsync(integrationEvent, CancellationToken.None);
        await dbContext.SaveChangesAsync();

        var message = await dbContext.OutboxMessages.SingleAsync();
        Assert.Equal(integrationEvent.EventId, message.EventId);
        Assert.Equal("workflow.stage-changed.v1", message.EventType);
        Assert.Equal(0, message.AttemptCount);
        Assert.Equal(0, (int)message.Status);

        using var payload = JsonDocument.Parse(message.Payload);
        Assert.Equal(integrationEvent.WorkflowInstanceId, payload.RootElement.GetProperty("workflowInstanceId").GetGuid());
        Assert.Equal(integrationEvent.BusinessType, payload.RootElement.GetProperty("businessType").GetString());
        Assert.Equal(integrationEvent.BusinessReference, payload.RootElement.GetProperty("businessReference").GetString());
        Assert.Equal(integrationEvent.CurrentNodeCode, payload.RootElement.GetProperty("currentNodeCode").GetString());
        Assert.Equal(integrationEvent.OccurredAtUtc, payload.RootElement.GetProperty("occurredAtUtc").GetDateTimeOffset());
    }
}
