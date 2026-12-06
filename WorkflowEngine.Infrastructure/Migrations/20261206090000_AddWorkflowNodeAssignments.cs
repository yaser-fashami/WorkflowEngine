using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Workflow.Infrastructure.Persistence;

#nullable disable

namespace WorkflowEngine.Infrastructure.Migrations;

[DbContext(typeof(WorkflowDbContext))]
[Migration("20261206090000_AddWorkflowNodeAssignments")]
public partial class AddWorkflowNodeAssignments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkflowNodeAssignments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                WorkflowNodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Type = table.Column<int>(type: "int", nullable: false),
                UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Role = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ModifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkflowNodeAssignments", x => x.Id);
                table.ForeignKey(
                    name: "FK_WorkflowNodeAssignments_WorkflowNodes_WorkflowNodeId",
                    column: x => x.WorkflowNodeId,
                    principalTable: "WorkflowNodes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkflowNodeAssignments_WorkflowNodeId",
            table: "WorkflowNodeAssignments",
            column: "WorkflowNodeId");

        migrationBuilder.Sql("""
            IF EXISTS (
                SELECT [WorkflowDefinitionId]
                FROM [WorkflowVersions]
                WHERE [Status] = 2
                GROUP BY [WorkflowDefinitionId]
                HAVING COUNT(*) > 1
            )
            BEGIN
                THROW 51000, 'Cannot enforce one published workflow version per definition: duplicate published versions exist.', 1;
            END;
            """);

        migrationBuilder.CreateIndex(
            name: "UX_WorkflowVersions_OnePublishedPerDefinition",
            table: "WorkflowVersions",
            column: "WorkflowDefinitionId",
            unique: true,
            filter: "[Status] = 2");

        migrationBuilder.Sql("""
            UPDATE definitions
            SET [Status] = 1, [IsActive] = 1
            FROM [WorkflowDefinitions] AS definitions
            WHERE definitions.[Code] = N'CONTRACT_APPROVAL'
              AND definitions.[Status] = 0
              AND EXISTS (
                  SELECT 1
                  FROM [WorkflowVersions] AS versions
                  WHERE versions.[WorkflowDefinitionId] = definitions.[Id]
                    AND versions.[Status] = 2
              );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_WorkflowVersions_OnePublishedPerDefinition",
            table: "WorkflowVersions");

        migrationBuilder.DropTable(name: "WorkflowNodeAssignments");
    }
}
