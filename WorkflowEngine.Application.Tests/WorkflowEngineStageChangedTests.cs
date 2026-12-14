using Workflow.Application.Abstractions;
using Workflow.Application.Commands;
using Workflow.Application.DTOs;
using Workflow.Application.Services;
using Workflow.Domain.Entities;
using Workflow.Domain.Enums;
using Workflow.Domain.ValueObjects;
using Xunit;

namespace WorkflowEngine.Application.Tests;

public sealed class WorkflowEngineStageChangedTests
{
    [Theory]
    [InlineData(WorkflowNodeType.Task)]
    [InlineData(WorkflowNodeType.Approval)]
    public async Task ExecuteActionAsync_EnteringTaskOrApprovalNode_EnqueuesStageChangedEvent(WorkflowNodeType nextNodeType)
    {
        var actorId = Guid.NewGuid();
        var definition = WorkflowDefinition.Create("STAGE_CHANGED_TEST", "Stage changed test");
        var version = definition.CreateVersion(1);

        var startNode = WorkflowNode.Create(version.Id, "START", "Start", WorkflowNodeType.Start);
        var firstNode = WorkflowNode.Create(version.Id, "FIRST_APPROVAL", "First approval", WorkflowNodeType.Approval);
        var nextNode = WorkflowNode.Create(version.Id, "NEXT_STAGE", "Next stage", nextNodeType);
        var endNode = WorkflowNode.Create(version.Id, "FINISH", "Finish", WorkflowNodeType.End);

        firstNode.AddUserAssignment(actorId);
        nextNode.AddUserAssignment(actorId);
        startNode.AddTransition(firstNode.Id);
        firstNode.AddTransition(nextNode.Id, "Approve");
        nextNode.AddTransition(endNode.Id, "Approve");

        version.AddNode(startNode);
        version.AddNode(firstNode);
        version.AddNode(nextNode);
        version.AddNode(endNode);
        version.Publish();
        definition.Publish();

        var definitionRepository = new FakeDefinitionRepository(definition);
        var instanceRepository = new FakeInstanceRepository();
        var versionRepository = new FakeVersionRepository(version);
        var outbox = new FakeOutbox();
        var unitOfWork = new FakeUnitOfWork();

        var engine = new Workflow.Application.Services.WorkflowEngine(
            definitionRepository,
            instanceRepository,
            new WorkflowAssignmentResolver(),
            unitOfWork,
            outbox,
            new AllowAssignedUserAuthorization(),
            versionRepository,
            new FakeTransitionResolver(),
            new FakeActionExecutionRepository());

        var command = new StartWorkflowCommand
        {
            WorkflowDefinitionCode = definition.Code,
            StartedByService = "sinahrm-api",
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CorrelationId = Guid.NewGuid().ToString("N"),
            IdempotencyKey = Guid.NewGuid().ToString("N"),
            ContractSchemaVersion = 1,
            Input = new { }
        };

        var started = await engine.StartAsync(command, CancellationToken.None);
        var instance = Assert.IsType<WorkflowInstance>(instanceRepository.Instance);
        var firstTask = Assert.Single(instance.Tasks);

        var firstActionRequestId = Guid.NewGuid();
        var firstActionCommand = new ExecuteWorkflowActionCommand(
            instance.Id, firstTask.Id, "Approve", actorId, firstActionRequestId);

        var firstActionResult = await engine.ExecuteActionAsync(
            firstActionCommand,
            CancellationToken.None);

        var saveChangesAfterFirstAction = unitOfWork.SaveChangesCalls;
        var replayedActionResult = await engine.ExecuteActionAsync(
            firstActionCommand,
            CancellationToken.None);

        Assert.Equal(firstActionResult.Id, replayedActionResult.Id);
        Assert.Equal(saveChangesAfterFirstAction, unitOfWork.SaveChangesCalls);

        await Assert.ThrowsAsync<Workflow.Application.Services.WorkflowEngine.WorkflowActionIdempotencyConflictException>(
            () => engine.ExecuteActionAsync(
                firstActionCommand with { Action = "Reject" },
                CancellationToken.None));

        var nextTask = Assert.Single(instance.Tasks.Where(x => x.WorkflowNodeId == nextNode.Id));
        await engine.ExecuteActionAsync(
            new ExecuteWorkflowActionCommand(instance.Id, nextTask.Id, "Approve", actorId, Guid.NewGuid()),
            CancellationToken.None);

        Assert.Equal(instance.Id, started.Id);
        Assert.Equal(2, outbox.StageChangedEvents.Count);
        Assert.Collection(
            outbox.StageChangedEvents,
            firstEvent =>
            {
                Assert.Equal(instance.Id, firstEvent.WorkflowInstanceId);
                Assert.Equal("EmploymentContract", firstEvent.BusinessType);
                Assert.Equal("123", firstEvent.BusinessReference);
                Assert.Equal("FIRST_APPROVAL", firstEvent.CurrentNodeCode);
                Assert.NotEqual(Guid.Empty, firstEvent.EventId);
                Assert.Equal(TimeSpan.Zero, firstEvent.OccurredAtUtc.Offset);
            },
            nextEvent =>
            {
                Assert.Equal(instance.Id, nextEvent.WorkflowInstanceId);
                Assert.Equal("EmploymentContract", nextEvent.BusinessType);
                Assert.Equal("123", nextEvent.BusinessReference);
                Assert.Equal("NEXT_STAGE", nextEvent.CurrentNodeCode);
                Assert.NotEqual(Guid.Empty, nextEvent.EventId);
                Assert.Equal(TimeSpan.Zero, nextEvent.OccurredAtUtc.Offset);
            });
        Assert.Single(outbox.CompletedEvents);
        Assert.Empty(outbox.RejectedEvents);
        Assert.Equal(3, unitOfWork.SaveChangesCalls);
    }

    [Fact]
    public async Task GetTasksAsync_ReturnsTasksWithAvailableActionsForCurrentPendingTask()
    {
        var actorId = Guid.NewGuid();
        var definition = WorkflowDefinition.Create("TASK_QUERY_TEST", "Task query test");
        var version = definition.CreateVersion(1);

        var startNode = WorkflowNode.Create(version.Id, "START", "Start", WorkflowNodeType.Start);
        var approvalNode = WorkflowNode.Create(version.Id, "MANAGER_APPROVAL", "Manager approval", WorkflowNodeType.Approval);
        var endNode = WorkflowNode.Create(version.Id, "FINISH", "Finish", WorkflowNodeType.End);

        approvalNode.AddUserAssignment(actorId);
        startNode.AddTransition(approvalNode.Id);
        approvalNode.AddTransition(endNode.Id, "Approve");
        approvalNode.AddTransition(endNode.Id, "Reject");

        version.AddNode(startNode);
        version.AddNode(approvalNode);
        version.AddNode(endNode);
        version.Publish();
        definition.Publish();

        var instanceRepository = new FakeInstanceRepository();
        var engine = new Workflow.Application.Services.WorkflowEngine(
            new FakeDefinitionRepository(definition),
            instanceRepository,
            new WorkflowAssignmentResolver(),
            new FakeUnitOfWork(),
            new FakeOutbox(),
            new AllowAssignedUserAuthorization(),
            new FakeVersionRepository(version),
            new FakeTransitionResolver(),
            new FakeActionExecutionRepository());

        var started = await engine.StartAsync(new StartWorkflowCommand
        {
            WorkflowDefinitionCode = definition.Code,
            StartedByService = "sinahrm-api",
            BusinessType = "EmploymentContract",
            BusinessReference = "123",
            CorrelationId = Guid.NewGuid().ToString("N"),
            IdempotencyKey = Guid.NewGuid().ToString("N"),
            ContractSchemaVersion = 1,
            Input = new { }
        }, CancellationToken.None);

        var tasks = await engine.GetTasksAsync(started.Id, CancellationToken.None);

        var task = Assert.Single(tasks);
        Assert.Equal("MANAGER_APPROVAL", task.NodeCode);
        Assert.Equal("Approval", task.Type);
        Assert.Equal("Pending", task.Status);
        Assert.Equal(actorId, task.AssignedUserId);
        Assert.Equal(new[] { "Approve", "Reject" }, task.AvailableActions.OrderBy(x => x));
    }

    private sealed class FakeActionExecutionRepository : IWorkflowActionExecutionRepository
    {
        private readonly Dictionary<(Guid WorkflowInstanceId, Guid ActionRequestId), WorkflowActionExecutionReplay> _executions = [];

        public Task<WorkflowActionExecutionReplay?> GetAsync(
            Guid workflowInstanceId,
            Guid actionRequestId,
            CancellationToken cancellationToken = default)
        {
            _executions.TryGetValue((workflowInstanceId, actionRequestId), out var replay);
            return Task.FromResult(replay);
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
            _executions[(workflowInstanceId, actionRequestId)] =
                new WorkflowActionExecutionReplay(payloadFingerprint, resultJson);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDefinitionRepository(WorkflowDefinition definition) : IWorkflowDefinitionRepository
    {
        public Task<WorkflowDefinition?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
            => Task.FromResult<WorkflowDefinition?>(definition.Code == code ? definition : null);
        public Task<WorkflowDefinition?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult<WorkflowDefinition?>(definition.Id == id ? definition : null);
        public Task<WorkflowDefinition?> GetByCodeWithVersionsAsync(string code, CancellationToken cancellationToken = default)
            => GetByCodeAsync(code, cancellationToken);
        public Task<IReadOnlyList<WorkflowDefinition>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<WorkflowDefinition>>([definition]);
        public Task AddAsync(WorkflowDefinition value, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Update(WorkflowDefinition value) { }
        public void Remove(WorkflowDefinition value) { }
    }

    private sealed class FakeInstanceRepository : IWorkflowInstanceRepository
    {
        public WorkflowInstance? Instance { get; private set; }
        public Task<WorkflowInstance?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Instance?.Id == id ? Instance : null);
        public Task<WorkflowInstance?> GetByIdWithTasksAsync(Guid id, CancellationToken cancellationToken = default)
            => GetByIdAsync(id, cancellationToken);
        public Task<WorkflowInstance?> GetByIdempotencyKeyAsync(string businessType, string businessReference, string idempotencyKey, CancellationToken cancellationToken = default)
            => Task.FromResult<WorkflowInstance?>(null);
        public Task AddAsync(WorkflowInstance instance, CancellationToken cancellationToken = default)
        {
            Instance = instance;
            return Task.CompletedTask;
        }
        public void Update(WorkflowInstance instance) => Instance = instance;
    }

    private sealed class FakeVersionRepository(WorkflowVersion version) : IWorkflowVersionRepository
    {
        public Task<WorkflowVersion?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
            => Task.FromResult<WorkflowVersion?>(version.Id == id ? version : null);
        public Task<WorkflowVersion?> GetPublishedAsync(Guid workflowDefinitionId, CancellationToken cancellationToken)
            => Task.FromResult<WorkflowVersion?>(version.WorkflowDefinitionId == workflowDefinitionId ? version : null);
        public Task AddAsync(WorkflowVersion value, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeTransitionResolver : IWorkflowTransitionResolver
    {
        public Task<WorkflowTransition?> ResolveAsync(WorkflowNode currentNode, string? action, WorkflowContext context, CancellationToken cancellationToken)
            => Task.FromResult(currentNode.OutgoingTransitions.FirstOrDefault(x =>
                string.Equals(x.Action, action, StringComparison.OrdinalIgnoreCase)));
    }

    private sealed class AllowAssignedUserAuthorization : IWorkflowTaskAuthorizationService
    {
        public Task<bool> CanExecuteAsync(WorkflowTask task, Guid userId, CancellationToken cancellationToken)
            => Task.FromResult(task.CanBePerformedBy(userId));
    }

    private sealed class FakeUnitOfWork : IWorkflowUnitOfWork
    {
        public int SaveChangesCalls { get; private set; }
        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            SaveChangesCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeOutbox : IWorkflowOutbox
    {
        public List<WorkflowStageChangedIntegrationEvent> StageChangedEvents { get; } = [];
        public List<WorkflowCompletedIntegrationEvent> CompletedEvents { get; } = [];
        public List<WorkflowRejectedIntegrationEvent> RejectedEvents { get; } = [];

        public Task AddAsync(WorkflowStageChangedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
        {
            StageChangedEvents.Add(integrationEvent);
            return Task.CompletedTask;
        }
        public Task AddAsync(WorkflowCompletedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
        {
            CompletedEvents.Add(integrationEvent);
            return Task.CompletedTask;
        }
        public Task AddAsync(WorkflowRejectedIntegrationEvent integrationEvent, CancellationToken cancellationToken)
        {
            RejectedEvents.Add(integrationEvent);
            return Task.CompletedTask;
        }
    }
}
