using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Workflow.Domain.Entities;
using Workflow.Infrastructure.Persistence.Entities;

namespace Workflow.Infrastructure.Persistence.Configurations;

public sealed class WorkflowActionExecutionConfiguration
    : IEntityTypeConfiguration<WorkflowActionExecution>
{
    public void Configure(EntityTypeBuilder<WorkflowActionExecution> builder)
    {
        builder.ToTable("WorkflowActionExecutions");

        builder.HasKey(x => new { x.WorkflowInstanceId, x.ActionRequestId })
            .HasName("PK_WorkflowActionExecutions");

        builder.Property(x => x.WorkflowInstanceId).IsRequired();
        builder.Property(x => x.ActionRequestId).IsRequired();
        builder.Property(x => x.TaskId).IsRequired();
        builder.Property(x => x.Action).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ActorUserId).IsRequired();
        builder.Property(x => x.PayloadFingerprint)
            .HasColumnType("char(64)")
            .HasMaxLength(64)
            .IsFixedLength()
            .IsRequired();
        builder.Property(x => x.ResultJson).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(x => x.CreatedAtUtc).IsRequired();

        builder.HasOne<WorkflowInstance>()
            .WithMany()
            .HasForeignKey(x => x.WorkflowInstanceId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
