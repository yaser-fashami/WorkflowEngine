using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Workflow.Infrastructure.Persistence;

#nullable disable

namespace WorkflowEngine.Infrastructure.Migrations;

[DbContext(typeof(WorkflowDbContext))]
[Migration("20261213120000_AddWorkflowActionExecutionIdempotency")]
public sealed partial class AddWorkflowActionExecutionIdempotency : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkflowActionExecutions",
            columns: table => new
            {
                WorkflowInstanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ActionRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TaskId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Action = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PayloadFingerprint = table.Column<string>(type: "char(64)", fixedLength: true, maxLength: 64, nullable: false),
                ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey(
                    name: "PK_WorkflowActionExecutions",
                    columns: x => new { x.WorkflowInstanceId, x.ActionRequestId });
                table.ForeignKey(
                    name: "FK_WorkflowActionExecutions_WorkflowInstances_WorkflowInstanceId",
                    column: x => x.WorkflowInstanceId,
                    principalTable: "WorkflowInstances",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "WorkflowActionExecutions");
    }
}
