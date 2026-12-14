using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Workflow.Application.Commands;
using Workflow.Application.Services;
using Workflow.Domain.Entities;
using Workflow.Domain.Enums;
using Workflow.Infrastructure;
using Workflow.Infrastructure.Persistence;
using Workflow.Infrastructure.Persistence.Outbox;
using Workflow.Infrastructure.Persistence.Repositories;
using Xunit;

namespace WorkflowEngine.Integration.Tests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
            Environment.GetEnvironmentVariable("WORKFLOWENGINE_TEST_SQLSERVER")))
        {
            Skip = "Set WORKFLOWENGINE_TEST_SQLSERVER to a SQL Server connection string with CREATE DATABASE and DROP DATABASE permissions.";
        }
    }
}

public sealed class WorkflowActionIdempotencySqlServerTests
{
    [SqlServerFact]
    public async Task ExecuteActionAsync_ReplayAndPayloadMismatch_AreEnforcedBySqlServer()
    {
        var serverConnectionString =
            Environment.GetEnvironmentVariable("WORKFLOWENGINE_TEST_SQLSERVER")
            ?? throw new InvalidOperationException("WORKFLOWENGINE_TEST_SQLSERVER is not configured.");

        var databaseName = $"WorkflowEngine_Integration_{Guid.NewGuid():N}";
        var masterConnectionString = new SqlConnectionStringBuilder(serverConnectionString)
        {
            InitialCatalog = "master"
        }.ConnectionString;

        await CreateDatabaseAsync(masterConnectionString, databaseName);

        try
        {
            var databaseConnectionString = new SqlConnectionStringBuilder(serverConnectionString)
            {
                InitialCatalog = databaseName
            }.ConnectionString;

            var options = new DbContextOptionsBuilder<WorkflowDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;

            await using var dbContext = new WorkflowDbContext(options);
            await dbContext.Database.MigrateAsync();

            var actorId = Guid.NewGuid();
            var definition = CreateApprovalWorkflow(actorId);

            dbContext.WorkflowDefinitions.Add(definition);
            await dbContext.SaveChangesAsync();

            var engine = CreateEngine(dbContext);
            var started = await engine.StartAsync(
                new StartWorkflowCommand
                {
                    WorkflowDefinitionCode = definition.Code,
                    StartedByService = "integration-tests",
                    BusinessType = "IntegrationTest",
                    BusinessReference = Guid.NewGuid().ToString("N"),
                    CorrelationId = Guid.NewGuid().ToString("N"),
                    IdempotencyKey = Guid.NewGuid().ToString("N"),
                    ContractSchemaVersion = 1,
                    Input = new { }
                },
                CancellationToken.None);

            var instance = await dbContext.WorkflowInstances
                .Include(x => x.Tasks)
                .ThenInclude(x => x.Assignments)
                .SingleAsync(x => x.Id == started.Id);

            var task = Assert.Single(instance.Tasks);
            var actionRequestId = Guid.NewGuid();
            var command = new ExecuteWorkflowActionCommand(
                instance.Id,
                task.Id,
                "Approve",
                actorId,
                actionRequestId);

            var firstResult = await engine.ExecuteActionAsync(
                command,
                CancellationToken.None);

            var outboxCountAfterFirstExecution =
                await dbContext.OutboxMessages.CountAsync();

            var replayedResult = await engine.ExecuteActionAsync(
                command,
                CancellationToken.None);

            Assert.Equal(firstResult.Id, replayedResult.Id);
            Assert.Equal(
                1,
                await dbContext.WorkflowActionExecutions.CountAsync(
                    x => x.WorkflowInstanceId == instance.Id &&
                         x.ActionRequestId == actionRequestId));
            Assert.Equal(
                outboxCountAfterFirstExecution,
                await dbContext.OutboxMessages.CountAsync());
            Assert.Equal(WorkflowTaskStatus.Completed, task.Status);

            await Assert.ThrowsAsync<Workflow.Application.Services.WorkflowEngine.WorkflowActionIdempotencyConflictException>(
                () => engine.ExecuteActionAsync(
                    command with { Action = "Reject" },
                    CancellationToken.None));
        }
        finally
        {
            await DropDatabaseAsync(masterConnectionString, databaseName);
        }
    }

    private static WorkflowDefinition CreateApprovalWorkflow(Guid actorId)
    {
        var definition = WorkflowDefinition.Create(
            $"ACTION_IDEMPOTENCY_{Guid.NewGuid():N}",
            "Action idempotency integration test");

        var version = definition.CreateVersion(1);
        var startNode = WorkflowNode.Create(
            version.Id,
            "START",
            "Start",
            WorkflowNodeType.Start);
        var approvalNode = WorkflowNode.Create(
            version.Id,
            "APPROVAL",
            "Approval",
            WorkflowNodeType.Approval);
        var endNode = WorkflowNode.Create(
            version.Id,
            "END",
            "End",
            WorkflowNodeType.End);

        approvalNode.AddUserAssignment(actorId);
        startNode.AddTransition(approvalNode.Id);
        approvalNode.AddTransition(endNode.Id, "Approve");

        version.AddNode(startNode);
        version.AddNode(approvalNode);
        version.AddNode(endNode);
        version.Publish();
        definition.Publish();

        return definition;
    }

    private static Workflow.Application.Services.WorkflowEngine CreateEngine(
        WorkflowDbContext dbContext)
    {
        return new Workflow.Application.Services.WorkflowEngine(
            new WorkflowDefinitionRepository(dbContext),
            new WorkflowInstanceRepository(dbContext),
            new WorkflowAssignmentResolver(),
            new WorkflowUnitOfWork(dbContext),
            new WorkflowOutboxRepository(dbContext),
            new WorkflowTaskAuthorizationService(),
            new WorkflowVersionRepository(dbContext),
            new WorkflowTransitionResolver(new WorkflowConditionEvaluator()),
            new WorkflowActionExecutionRepository(dbContext));
    }

    private static async Task CreateDatabaseAsync(
        string masterConnectionString,
        string databaseName)
    {
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{databaseName}]";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task DropDatabaseAsync(
        string masterConnectionString,
        string databaseName)
    {
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText =
            $"IF DB_ID(N'{databaseName}') IS NOT NULL " +
            $"BEGIN " +
            $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{databaseName}]; " +
            $"END";
        await command.ExecuteNonQueryAsync();
    }
}
