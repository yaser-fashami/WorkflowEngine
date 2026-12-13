namespace Workflow.Application.DTOs;

public sealed record WorkflowActionExecutionReplay(
    string PayloadFingerprint,
    string ResultJson);
