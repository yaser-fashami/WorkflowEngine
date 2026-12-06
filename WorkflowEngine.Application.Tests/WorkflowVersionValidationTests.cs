using Workflow.Domain.Entities;
using Workflow.Domain.Enums;
using Xunit;

namespace WorkflowEngine.Application.Tests;

public sealed class WorkflowVersionValidationTests
{
    [Fact]
    public void Publish_WithValidUserAssignmentsAndTerminalPaths_ShouldSucceed()
    {
        var definition = WorkflowDefinition.Create("TEST_APPROVAL", "Test Approval");
        var version = definition.CreateVersion(1);
        var start = WorkflowNode.Create(version.Id, "START", "Start", WorkflowNodeType.Start);
        var approval = WorkflowNode.Create(version.Id, "APPROVAL", "Approval", WorkflowNodeType.Approval);
        var end = WorkflowNode.Create(version.Id, "END", "End", WorkflowNodeType.End);

        approval.AddUserAssignment(Guid.NewGuid());
        start.AddTransition(approval.Id);
        approval.AddTransition(end.Id, "Approve");
        approval.AddTransition(end.Id, "Reject");

        version.AddNode(start);
        version.AddNode(approval);
        version.AddNode(end);

        version.Publish();
        definition.Publish();

        Assert.Equal(WorkflowVersionStatus.Published, version.Status);
        Assert.Equal(WorkflowStatus.Published, definition.Status);
        Assert.True(definition.IsActive);
    }

    [Fact]
    public void Publish_WithApprovalNodeWithoutAssignment_ShouldFail()
    {
        var version = CreateVersionWithApprovalGraph(assignApproval: false);

        var exception = Assert.Throws<InvalidOperationException>(version.Publish);

        Assert.Contains("valid User assignment", exception.Message);
    }

    [Fact]
    public void Publish_WithRejectTransitionToNonEndNode_ShouldFail()
    {
        var version = WorkflowVersion.Create(Guid.NewGuid(), 1);
        var start = WorkflowNode.Create(version.Id, "START", "Start", WorkflowNodeType.Start);
        var approval = WorkflowNode.Create(version.Id, "APPROVAL", "Approval", WorkflowNodeType.Approval);
        var intermediate = WorkflowNode.Create(version.Id, "INTERMEDIATE", "Intermediate", WorkflowNodeType.Task);
        var end = WorkflowNode.Create(version.Id, "END", "End", WorkflowNodeType.End);

        approval.AddUserAssignment(Guid.NewGuid());
        intermediate.AddUserAssignment(Guid.NewGuid());
        start.AddTransition(approval.Id);
        approval.AddTransition(intermediate.Id, "Reject");
        approval.AddTransition(end.Id, "Approve");
        intermediate.AddTransition(end.Id);

        version.AddNode(start);
        version.AddNode(approval);
        version.AddNode(intermediate);
        version.AddNode(end);

        var exception = Assert.Throws<InvalidOperationException>(version.Publish);

        Assert.Contains("Reject transition", exception.Message);
    }

    [Fact]
    public void Publish_WithUnreachableNode_ShouldFail()
    {
        var version = WorkflowVersion.Create(Guid.NewGuid(), 1);
        var start = WorkflowNode.Create(version.Id, "START", "Start", WorkflowNodeType.Start);
        var end = WorkflowNode.Create(version.Id, "END", "End", WorkflowNodeType.End);
        var orphan = WorkflowNode.Create(version.Id, "ORPHAN", "Orphan", WorkflowNodeType.Task);

        orphan.AddUserAssignment(Guid.NewGuid());
        start.AddTransition(end.Id);

        version.AddNode(start);
        version.AddNode(end);
        version.AddNode(orphan);

        var exception = Assert.Throws<InvalidOperationException>(version.Publish);

        Assert.Contains("unreachable nodes", exception.Message);
    }

    [Fact]
    public void Publish_WithReachableCycleThatCannotReachEnd_ShouldFail()
    {
        var version = WorkflowVersion.Create(Guid.NewGuid(), 1);
        var start = WorkflowNode.Create(version.Id, "START", "Start", WorkflowNodeType.Start);
        var firstTask = WorkflowNode.Create(version.Id, "TASK_1", "Task 1", WorkflowNodeType.Task);
        var secondTask = WorkflowNode.Create(version.Id, "TASK_2", "Task 2", WorkflowNodeType.Task);
        var end = WorkflowNode.Create(version.Id, "END", "End", WorkflowNodeType.End);

        firstTask.AddUserAssignment(Guid.NewGuid());
        secondTask.AddUserAssignment(Guid.NewGuid());

        start.AddTransition(firstTask.Id);
        start.AddTransition(end.Id);
        firstTask.AddTransition(secondTask.Id);
        secondTask.AddTransition(firstTask.Id);

        version.AddNode(start);
        version.AddNode(firstTask);
        version.AddNode(secondTask);
        version.AddNode(end);

        var exception = Assert.Throws<InvalidOperationException>(version.Publish);

        Assert.Contains("cannot reach an End node", exception.Message);
    }

    [Fact]
    public void EndNode_CannotHaveOutgoingTransition()
    {
        var versionId = Guid.NewGuid();
        var end = WorkflowNode.Create(versionId, "END", "End", WorkflowNodeType.End);

        Assert.Throws<InvalidOperationException>(() => end.AddTransition(Guid.NewGuid()));
    }

    [Fact]
    public void DefinitionPublish_WithoutPublishedVersion_ShouldFail()
    {
        var definition = WorkflowDefinition.Create("DRAFT_ONLY", "Draft only");
        definition.CreateVersion(1);

        Assert.Throws<InvalidOperationException>(definition.Publish);
    }

    [Fact]
    public void DefinitionArchive_ShouldDeactivateDefinition()
    {
        var definition = WorkflowDefinition.Create("ARCHIVE_TEST", "Archive test");
        var version = CreateVersionWithApprovalGraph(assignApproval: true);
        definition.CreateVersion(1);
        // The helper creates its own version; publish a separate valid aggregate version.
        var aggregateVersion = definition.Versions.Single();
        foreach (var node in version.Nodes)
        {
            // Nodes belong to another version and cannot be attached to this aggregate.
            // This test exercises the archive lifecycle independently of graph persistence.
        }
        // Definition publication is intentionally not required to archive a draft definition.
        definition.Archive();

        Assert.Equal(WorkflowStatus.Archived, definition.Status);
        Assert.False(definition.IsActive);
    }

    private static WorkflowVersion CreateVersionWithApprovalGraph(bool assignApproval)
    {
        var version = WorkflowVersion.Create(Guid.NewGuid(), 1);
        var start = WorkflowNode.Create(version.Id, "START", "Start", WorkflowNodeType.Start);
        var approval = WorkflowNode.Create(version.Id, "APPROVAL", "Approval", WorkflowNodeType.Approval);
        var end = WorkflowNode.Create(version.Id, "END", "End", WorkflowNodeType.End);

        if (assignApproval)
            approval.AddUserAssignment(Guid.NewGuid());

        start.AddTransition(approval.Id);
        approval.AddTransition(end.Id, "Approve");
        approval.AddTransition(end.Id, "Reject");

        version.AddNode(start);
        version.AddNode(approval);
        version.AddNode(end);
        return version;
    }
}
