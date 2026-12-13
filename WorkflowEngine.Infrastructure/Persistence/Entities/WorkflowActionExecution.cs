namespace Workflow.Infrastructure.Persistence.Entities;

public sealed class WorkflowActionExecution
{
    public Guid WorkflowInstanceId { get; set; }
    public Guid ActionRequestId { get; set; }
    public Guid TaskId { get; set; }
    public string Action { get; set; } = null!;
    public Guid ActorUserId { get; set; }
    public string PayloadFingerprint { get; set; } = null!;
    public string ResultJson { get; set; } = null!;
    public DateTimeOffset CreatedAtUtc { get; set; }
}
