using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workflow.Application.Abstractions;
using Workflow.Application.Commands;
using Workflow.Application.DTOs;
using WorkflowEngine.API.BackgroundServices;
using Xunit;

namespace WorkflowEngine.API.Tests;

public sealed class WorkflowsControllerTests
{
    private static readonly Guid WorkflowInstanceId =
        Guid.Parse("b4d7f0e2-7f6a-4a63-8c5a-8d0d5f3b1a21");

    [Fact]
    public async Task GetTasks_WithWorkflowExecuteScope_ReturnsOkAndTaskCollection()
    {
        using var factory = new WorkflowEngineApiFactory(new FakeWorkflowEngine());
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.AuthenticatedHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.ServiceIdHeader, "sinahrm-api");
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.ScopeHeader, "workflow.execute");

        var response = await client.GetAsync($"/api/v1/workflows/{WorkflowInstanceId:D}/tasks");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("[]", body);
    }

    [Fact]
    public async Task GetTasks_WithPopulatedTasks_SerializesAllDtoFieldsAndNullableValues()
    {
        var taskId = Guid.Parse("1a9d8e7f-6c5b-4a32-9d8e-7f6c5b4a3210");
        var nodeId = Guid.Parse("2b0e9f80-7d6c-4b43-ae9f-806d7c5b4321");
        var assignedUserId = Guid.Parse("3c1fa091-8e7d-4c54-bfa0-917e8d6c5432");
        var departmentId = Guid.Parse("4d20b1a2-9f8e-4d65-80b1-a28f9e7d6543");
        var completedBy = Guid.Parse("5e31c2b3-a09f-4e76-91c2-b390af8e7654");
        var dueDate = new DateTimeOffset(2026, 12, 14, 10, 30, 0, TimeSpan.FromHours(3.5));
        var completedAt = new DateTimeOffset(2026, 12, 13, 9, 15, 0, TimeSpan.Zero);

        var fake = new FakeWorkflowEngine
        {
            Tasks =
            [
                new WorkflowTaskDto
                {
                    Id = taskId,
                    WorkflowInstanceId = WorkflowInstanceId,
                    NodeId = nodeId,
                    NodeCode = "MANAGER_APPROVAL",
                    NodeName = "Manager approval",
                    Type = "Approval",
                    Status = "Completed",
                    AssignmentType = "User",
                    AssignedUserId = assignedUserId,
                    AssignedRole = "HRManager",
                    AssignedDepartmentId = departmentId,
                    DueDate = dueDate,
                    CompletedAt = completedAt,
                    CompletedBy = completedBy,
                    AvailableActions = ["Approve", "Reject"]
                },
                new WorkflowTaskDto
                {
                    Id = Guid.NewGuid(),
                    WorkflowInstanceId = WorkflowInstanceId,
                    NodeId = nodeId,
                    NodeCode = "CEO_APPROVAL",
                    NodeName = null,
                    Type = "Approval",
                    Status = "Pending",
                    AssignmentType = "User",
                    AssignedUserId = assignedUserId,
                    AssignedRole = null,
                    AssignedDepartmentId = null,
                    DueDate = null,
                    CompletedAt = null,
                    CompletedBy = null,
                    AvailableActions = []
                }
            ]
        };

        using var factory = new WorkflowEngineApiFactory(fake);
        using var client = CreateAuthorizedClient(factory);

        var response = await client.GetAsync($"/api/v1/workflows/{WorkflowInstanceId:D}/tasks");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var tasks = document.RootElement;
        Assert.Equal(JsonValueKind.Array, tasks.ValueKind);
        Assert.Equal(2, tasks.GetArrayLength());

        var completedTask = tasks[0];
        Assert.Equal(taskId, completedTask.GetProperty("id").GetGuid());
        Assert.Equal(WorkflowInstanceId, completedTask.GetProperty("workflowInstanceId").GetGuid());
        Assert.Equal(nodeId, completedTask.GetProperty("nodeId").GetGuid());
        Assert.Equal("MANAGER_APPROVAL", completedTask.GetProperty("nodeCode").GetString());
        Assert.Equal("Manager approval", completedTask.GetProperty("nodeName").GetString());
        Assert.Equal("Approval", completedTask.GetProperty("type").GetString());
        Assert.Equal("Completed", completedTask.GetProperty("status").GetString());
        Assert.Equal("User", completedTask.GetProperty("assignmentType").GetString());
        Assert.Equal(assignedUserId, completedTask.GetProperty("assignedUserId").GetGuid());
        Assert.Equal("HRManager", completedTask.GetProperty("assignedRole").GetString());
        Assert.Equal(departmentId, completedTask.GetProperty("assignedDepartmentId").GetGuid());
        Assert.Equal(dueDate, completedTask.GetProperty("dueDate").GetDateTimeOffset());
        Assert.Equal(completedAt, completedTask.GetProperty("completedAt").GetDateTimeOffset());
        Assert.Equal(completedBy, completedTask.GetProperty("completedBy").GetGuid());
        Assert.Equal(
            new[] { "Approve", "Reject" },
            completedTask.GetProperty("availableActions").EnumerateArray()
                .Select(action => action.GetString()).ToArray());

        var pendingTask = tasks[1];
        Assert.Equal(JsonValueKind.Null, pendingTask.GetProperty("nodeName").ValueKind);
        Assert.Equal(JsonValueKind.Null, pendingTask.GetProperty("assignedRole").ValueKind);
        Assert.Equal(JsonValueKind.Null, pendingTask.GetProperty("assignedDepartmentId").ValueKind);
        Assert.Equal(JsonValueKind.Null, pendingTask.GetProperty("dueDate").ValueKind);
        Assert.Equal(JsonValueKind.Null, pendingTask.GetProperty("completedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, pendingTask.GetProperty("completedBy").ValueKind);
        Assert.Empty(pendingTask.GetProperty("availableActions").EnumerateArray());
    }

    [Fact]
    public async Task GetTasks_WhenWorkflowDoesNotExist_ReturnsNotFound()
    {
        using var factory = new WorkflowEngineApiFactory(
            new FakeWorkflowEngine { ThrowNotFound = true });
        using var client = CreateAuthorizedClient(factory);

        var response = await client.GetAsync($"/api/v1/workflows/{WorkflowInstanceId:D}/tasks");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetTasks_WithEmptyWorkflowId_ReturnsBadRequest()
    {
        using var factory = new WorkflowEngineApiFactory(new FakeWorkflowEngine());
        using var client = CreateAuthorizedClient(factory);

        var response = await client.GetAsync($"/api/v1/workflows/{Guid.Empty:D}/tasks");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetTasks_WithoutAuthenticatedService_ReturnsUnauthorized()
    {
        using var factory = new WorkflowEngineApiFactory(new FakeWorkflowEngine());
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/v1/workflows/{WorkflowInstanceId:D}/tasks");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("sinahrm-api", "workflow.start")]
    [InlineData("another-service", "workflow.execute")]
    [InlineData("sinahrm-api", "")]
    public async Task GetTasks_WithoutRequiredServiceIdentityAndScope_ReturnsForbidden(
        string serviceId,
        string scope)
    {
        using var factory = new WorkflowEngineApiFactory(new FakeWorkflowEngine());
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.AuthenticatedHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.ServiceIdHeader, serviceId);
        if (!string.IsNullOrEmpty(scope))
            client.DefaultRequestHeaders.Add(TestAuthenticationHandler.ScopeHeader, scope);

        var response = await client.GetAsync($"/api/v1/workflows/{WorkflowInstanceId:D}/tasks");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static HttpClient CreateAuthorizedClient(WorkflowEngineApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.AuthenticatedHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.ServiceIdHeader, "sinahrm-api");
        client.DefaultRequestHeaders.Add(TestAuthenticationHandler.ScopeHeader, "workflow.execute");
        return client;
    }
}

internal sealed class WorkflowEngineApiFactory : WebApplicationFactory<Program>
{
    private readonly IWorkflowEngine _workflowEngine;

    public WorkflowEngineApiFactory(IWorkflowEngine workflowEngine)
    {
        _workflowEngine = workflowEngine;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IWorkflowEngine>();
            services.AddSingleton(_workflowEngine);

            // Remove only database-backed application workers. Keep the host's
            // GenericWebHostService so WebApplicationFactory can serve HTTP requests.
            var hostedWorkers = services
                .Where(descriptor =>
                    descriptor.ServiceType == typeof(IHostedService) &&
                    (descriptor.ImplementationType == typeof(WorkflowOutboxReaperHostedService) ||
                     descriptor.ImplementationType == typeof(WorkflowOutboxDispatcherHostedService)))
                .ToArray();

            foreach (var hostedWorker in hostedWorkers)
                services.Remove(hostedWorker);

            services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = TestAuthenticationHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthenticationHandler.SchemeName;
                options.DefaultForbidScheme = TestAuthenticationHandler.SchemeName;
            }).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                TestAuthenticationHandler.SchemeName,
                _ => { });
        });
    }
}

internal sealed class TestAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "WorkflowEngineApiTests";
    public const string AuthenticatedHeader = "X-Test-Authenticated";
    public const string ServiceIdHeader = "X-Test-Service-Id";
    public const string ScopeHeader = "X-Test-Scope";

    public TestAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!string.Equals(Request.Headers[AuthenticatedHeader], "true", StringComparison.Ordinal))
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "integration-test-service")
        };

        var serviceId = Request.Headers[ServiceIdHeader].ToString();
        if (!string.IsNullOrWhiteSpace(serviceId))
            claims.Add(new Claim("service_id", serviceId));

        var scope = Request.Headers[ScopeHeader].ToString();
        if (!string.IsNullOrWhiteSpace(scope))
            claims.Add(new Claim("scope", scope));

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

internal sealed class FakeWorkflowEngine : IWorkflowEngine
{
    public bool ThrowNotFound { get; init; }

    public IReadOnlyCollection<WorkflowTaskDto> Tasks { get; init; } = [];

    public Task<IReadOnlyCollection<WorkflowTaskDto>> GetTasksAsync(
        Guid workflowInstanceId,
        CancellationToken cancellationToken = default)
    {
        if (ThrowNotFound)
            throw new KeyNotFoundException("Workflow instance was not found.");

        return Task.FromResult(Tasks);
    }

    public Task<WorkflowInstanceDto> StartAsync(
        StartWorkflowCommand command,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<AuthorizationCheckDto> CheckAuthorizationAsync(
        Guid workflowInstanceId,
        Guid taskId,
        string action,
        Guid actorUserId,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<WorkflowInstanceDto> ExecuteActionAsync(
        ExecuteWorkflowActionCommand command,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
