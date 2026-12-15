using Microsoft.Data.SqlClient;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

internal sealed class ConcurrentLedgerReadBarrier(int expectedReaders) : DbCommandInterceptor
{
    private readonly TaskCompletionSource<bool> _allReadersReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _readerCount;

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("WorkflowActionExecutions", StringComparison.OrdinalIgnoreCase) &&
            command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            if (Interlocked.Increment(ref _readerCount) == expectedReaders)
                _allReadersReady.TrySetResult(true);

            await _allReadersReady.Task.WaitAsync(cancellationToken);
        }

        return result;
    }
}


internal sealed class ConcurrentWorkflowInstanceReadBarrier(int expectedReaders) : DbCommandInterceptor
{
    private readonly TaskCompletionSource<bool> _allReadersReady =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _readerCount;

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("WorkflowInstances", StringComparison.OrdinalIgnoreCase) &&
            command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
        {
            if (Interlocked.Increment(ref _readerCount) == expectedReaders)
                _allReadersReady.TrySetResult(true);

            await _allReadersReady.Task.WaitAsync(cancellationToken);
        }

        return result;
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

    [SqlServerFact]
    public async Task ExecuteActionAsync_ConcurrentRequestsWithSameActionRequestId_CommitOnlyOnce()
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

            var seedOptions = new DbContextOptionsBuilder<WorkflowDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;

            Guid actorId = Guid.NewGuid();
            Guid workflowInstanceId;
            Guid taskId;
            Guid actionRequestId = Guid.NewGuid();
            int outboxCountBeforeAction;

            await using (var seedContext = new WorkflowDbContext(seedOptions))
            {
                await seedContext.Database.MigrateAsync();

                var definition = CreateApprovalWorkflow(actorId);
                seedContext.WorkflowDefinitions.Add(definition);
                await seedContext.SaveChangesAsync();

                var engine = CreateEngine(seedContext);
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

                workflowInstanceId = started.Id;
                var instance = await seedContext.WorkflowInstances
                    .Include(x => x.Tasks)
                    .SingleAsync(x => x.Id == workflowInstanceId);
                taskId = Assert.Single(instance.Tasks).Id;
                outboxCountBeforeAction = await seedContext.OutboxMessages.CountAsync();
            }

            // Both requests must complete their initial ledger read before either
            // request continues to load and mutate the workflow instance.
            var ledgerReadBarrier = new ConcurrentLedgerReadBarrier(expectedReaders: 2);
            var concurrentOptions = new DbContextOptionsBuilder<WorkflowDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(ledgerReadBarrier)
                .Options;

            var command = new ExecuteWorkflowActionCommand(
                workflowInstanceId,
                taskId,
                "Approve",
                actorId,
                actionRequestId);

            async Task<Guid> ExecuteWithOwnContextAsync()
            {
                await using var context = new WorkflowDbContext(concurrentOptions);
                var engine = CreateEngine(context);
                var result = await engine.ExecuteActionAsync(command, CancellationToken.None);
                return result.Id;
            }

            var results = await Task.WhenAll(
                ExecuteWithOwnContextAsync(),
                ExecuteWithOwnContextAsync());

            Assert.Equal(results[0], results[1]);

            await using var verificationContext = new WorkflowDbContext(seedOptions);

            Assert.Equal(
                1,
                await verificationContext.WorkflowActionExecutions.CountAsync(
                    x => x.WorkflowInstanceId == workflowInstanceId &&
                         x.ActionRequestId == actionRequestId));

            Assert.Equal(
                outboxCountBeforeAction + 1,
                await verificationContext.OutboxMessages.CountAsync());

            var persistedTask = await verificationContext.WorkflowTasks
                .SingleAsync(x => x.Id == taskId);
            Assert.Equal(WorkflowTaskStatus.Completed, persistedTask.Status);
        }
        finally
        {
            await DropDatabaseAsync(masterConnectionString, databaseName);
        }
    }

    [SqlServerFact]
    public async Task ExecuteActionAsync_ConcurrentRequestsWithDifferentActionRequestIds_OnlyOneCommits()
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
            var seedOptions = new DbContextOptionsBuilder<WorkflowDbContext>()
                .UseSqlServer(databaseConnectionString)
                .Options;

            var actorId = Guid.NewGuid();
            Guid workflowInstanceId;
            Guid taskId;
            int outboxCountBeforeAction;

            await using (var seedContext = new WorkflowDbContext(seedOptions))
            {
                await seedContext.Database.MigrateAsync();
                var definition = CreateApprovalWorkflow(actorId);
                seedContext.WorkflowDefinitions.Add(definition);
                await seedContext.SaveChangesAsync();

                var engine = CreateEngine(seedContext);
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

                workflowInstanceId = started.Id;
                var instance = await seedContext.WorkflowInstances
                    .Include(x => x.Tasks)
                    .SingleAsync(x => x.Id == workflowInstanceId);
                taskId = Assert.Single(instance.Tasks).Id;
                outboxCountBeforeAction = await seedContext.OutboxMessages.CountAsync();
            }

            // Force both requests to observe an empty ledger and the same pre-action
            // WorkflowInstance snapshot before either is allowed to continue.
            var ledgerBarrier = new ConcurrentLedgerReadBarrier(expectedReaders: 2);
            var instanceBarrier = new ConcurrentWorkflowInstanceReadBarrier(expectedReaders: 2);
            var concurrentOptions = new DbContextOptionsBuilder<WorkflowDbContext>()
                .UseSqlServer(databaseConnectionString)
                .AddInterceptors(ledgerBarrier, instanceBarrier)
                .Options;

            async Task<(Guid? ResultId, Exception? Error)> ExecuteAsync(Guid actionRequestId)
            {
                await using var context = new WorkflowDbContext(concurrentOptions);
                var engine = CreateEngine(context);
                try
                {
                    var result = await engine.ExecuteActionAsync(
                        new ExecuteWorkflowActionCommand(
                            workflowInstanceId, taskId, "Approve", actorId, actionRequestId),
                        CancellationToken.None);
                    return (result.Id, null);
                }
                catch (Exception exception)
                {
                    return (null, exception);
                }
            }

            var outcomes = await Task.WhenAll(
                ExecuteAsync(Guid.NewGuid()),
                ExecuteAsync(Guid.NewGuid()));

            Assert.Single(outcomes.Where(x => x.ResultId.HasValue));
            var rejectedOutcome = Assert.Single(outcomes.Where(x => x.Error is not null));
            Assert.IsType<Workflow.Application.Services.WorkflowEngine.WorkflowActionConcurrencyException>(rejectedOutcome.Error);

            await using var verificationContext = new WorkflowDbContext(seedOptions);
            Assert.Equal(1, await verificationContext.WorkflowActionExecutions.CountAsync(
                x => x.WorkflowInstanceId == workflowInstanceId));
            Assert.Equal(outboxCountBeforeAction + 1,
                await verificationContext.OutboxMessages.CountAsync());

            var persistedTask = await verificationContext.WorkflowTasks.SingleAsync(x => x.Id == taskId);
            Assert.Equal(WorkflowTaskStatus.Completed, persistedTask.Status);
            var persistedInstance = await verificationContext.WorkflowInstances
                .SingleAsync(x => x.Id == workflowInstanceId);
            Assert.Equal(WorkflowInstanceStatus.Completed, persistedInstance.Status);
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
