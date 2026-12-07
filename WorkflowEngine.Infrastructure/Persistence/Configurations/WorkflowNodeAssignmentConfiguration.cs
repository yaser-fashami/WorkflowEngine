using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Workflow.Domain.Entities;

namespace Workflow.Infrastructure.Persistence.Configurations;

public sealed class WorkflowNodeAssignmentConfiguration : IEntityTypeConfiguration<WorkflowNodeAssignment>
{
    public void Configure(EntityTypeBuilder<WorkflowNodeAssignment> builder)
    {
        builder.ToTable("WorkflowNodeAssignments");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.WorkflowNodeId).IsRequired();
        builder.Property(x => x.Type).IsRequired();
        builder.Property(x => x.UserId);
        builder.Property(x => x.Role).HasMaxLength(100);
        builder.Property(x => x.DepartmentId);

        builder.HasOne<WorkflowNode>()
            .WithMany(x => x.Assignments)
            .HasForeignKey(x => x.WorkflowNodeId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => x.WorkflowNodeId);
        builder.HasIndex(x => x.UserId);
    }
}
