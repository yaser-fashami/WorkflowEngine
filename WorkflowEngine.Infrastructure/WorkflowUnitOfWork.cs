using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Workflow.Infrastructure.Persistence;
using static Workflow.Application.Services.WorkflowEngine;

namespace Workflow.Infrastructure;

public class WorkflowUnitOfWork : IWorkflowUnitOfWork
{
    private const string IndexName = "UX_WorkflowInstances_BusinessScope_IdempotencyKey";
    private const string ActionIndexName = "PK_WorkflowActionExecutions";
    private readonly WorkflowDbContext _dbContext;
    public WorkflowUnitOfWork(WorkflowDbContext dbContext) => _dbContext = dbContext;
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try { await _dbContext.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException exception)
        {
            DetachPendingChanges();
            throw new Workflow.Application.Services.WorkflowEngine.WorkflowActionConcurrencyException(exception);
        }
        catch (DbUpdateException exception) when (IsIdempotencyViolation(exception))
        {
            DetachPendingChanges();
            if (IsConstraintViolation(exception, ActionIndexName))
                throw new Workflow.Application.Services.WorkflowEngine.WorkflowActionExecutionIdempotencyRaceException(exception);
            throw new WorkflowInstanceIdempotencyRaceException(exception);
        }
    }

    private void DetachPendingChanges()
    {
        foreach (var entry in _dbContext.ChangeTracker.Entries()
                     .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                     .ToArray())
            entry.State = EntityState.Detached;
    }
    private static bool IsIdempotencyViolation(Exception exception) =>
        IsConstraintViolation(exception, IndexName) || IsConstraintViolation(exception, ActionIndexName);

    private static bool IsConstraintViolation(Exception exception, string constraintName)
    {
        for (var current = exception; current is not null; current = current.InnerException!)
            if (current is SqlException sql && (sql.Number == 2601 || sql.Number == 2627) && sql.Message.Contains(constraintName, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}