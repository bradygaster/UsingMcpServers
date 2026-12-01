using System.Text.Json;
using System.Text.Json.Nodes;
using McpShowcase.Server.Tasks;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;
using Xunit;

namespace McpShowcase.Tests;

public sealed class TasksTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("tasks-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    private (string, string)[] Settings(int stepDelayMs = 50) =>
    [
        ("Tasks:ConnectionString", $"Data Source={Path.Combine(_directory, "tasks.db")}"),
        ("Tasks:StepDelayMilliseconds", stepDelayMs.ToString()),
        ("Tasks:PollIntervalMilliseconds", "50"),
    ];

    private static CallToolRequestParams Call(string name, Dictionary<string, JsonElement>? arguments = null) =>
        new() { Name = name, Arguments = arguments ?? [] };

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static async Task<GetTaskResult> WaitForAsync(McpClient client, string taskId, McpTaskStatus status)
    {
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < 200; i++)
        {
            var task = await client.GetTaskAsync(taskId, ct);
            if (task.Status == status)
            {
                return task;
            }

            await Task.Delay(50, ct);
        }

        throw new TimeoutException($"Task {taskId} never reached {status}.");
    }

    private static CallToolResult ToolResult(GetTaskResult task) =>
        Assert.IsType<CompletedTaskResult>(task).Result.Deserialize<CallToolResult>(McpJsonUtilities.DefaultOptions)!;

    [Fact]
    public async Task GenerateReport_AsTask_GoesFromWorkingToCompleted()
    {
        ProtocolRevision.RequireModern("the io.modelcontextprotocol/tasks extension");
        await using var server = await ShowcaseServer.StartAsync(Settings());

        var created = await server.Client.CallToolAsTaskAsync(
            Call("generate_report", new() { ["topic"] = Json("tides"), ["sections"] = Json(3) }), TestContext.Current.CancellationToken);

        Assert.True(created.IsTask);
        Assert.Equal(McpTaskStatus.Working, created.TaskCreated!.Status);
        Assert.Equal(50, created.TaskCreated.PollIntervalMs);

        var done = await WaitForAsync(server.Client, created.TaskCreated.TaskId, McpTaskStatus.Completed);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(ToolResult(done).Content)).Text;
        Assert.Contains("# Report: tides", text);
        Assert.Contains("## Section 3", text);
    }

    [Fact]
    public async Task GenerateReport_WithoutTaskOptIn_ReturnsInline()
    {
        await using var server = await ShowcaseServer.StartAsync(Settings());

        var result = await server.Client.CallToolAsync(
            "generate_report", new Dictionary<string, object?> { ["topic"] = "tides", ["sections"] = 1 }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("## Section 1", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task ApproveDeployment_GoesThroughInputRequiredToCompleted()
    {
        ProtocolRevision.RequireModern("the io.modelcontextprotocol/tasks extension");
        await using var server = await ShowcaseServer.StartAsync(Settings());
        var ct = TestContext.Current.CancellationToken;

        var created = await server.Client.CallToolAsTaskAsync(Call("approve_deployment", new() { ["environment"] = Json("staging") }), ct);
        var taskId = created.TaskCreated!.TaskId;

        var waiting = Assert.IsType<InputRequiredTaskResult>(await WaitForAsync(server.Client, taskId, McpTaskStatus.InputRequired));
        var (key, request) = Assert.Single(waiting.InputRequests!);
        Assert.Equal("elicitation/create", request.Method);
        Assert.Equal("Deploy to staging?", request.ElicitationParams!.Message);

        await server.Client.UpdateTaskAsync(
            new UpdateTaskRequestParams
            {
                TaskId = taskId,
                InputResponses = new Dictionary<string, InputResponse>
                {
                    [key] = InputResponse.FromElicitResult(new ElicitResult { Action = "accept", Content = new Dictionary<string, JsonElement> { ["approve"] = Json(true) } }),
                },
            },
            ct);

        var done = await WaitForAsync(server.Client, taskId, McpTaskStatus.Completed);
        Assert.Contains("approved", Assert.IsType<TextContentBlock>(Assert.Single(ToolResult(done).Content)).Text);
    }

    [Fact]
    public async Task ApproveDeployment_WithoutTaskOptIn_IsRejected()
    {
        await using var server = await ShowcaseServer.StartAsync(Settings());

        // Sent raw because the SDK client surfaces this HTTP 400 as an HttpRequestException rather than an MCP error.
        var response = await RawToolCall.CallAsync(server, "approve_deployment", new JsonObject { ["environment"] = "staging" }, new JsonObject());

        Assert.Equal(-32021, (int?)response["error"]!["code"]);
        Assert.NotNull(response["error"]!["data"]!["requiredCapabilities"]!["extensions"]!["io.modelcontextprotocol/tasks"]);
    }

    [Fact]
    public async Task RunFailingJob_EndsFailedWithTheProtocolError()
    {
        ProtocolRevision.RequireModern("the io.modelcontextprotocol/tasks extension");
        await using var server = await ShowcaseServer.StartAsync(Settings());

        var created = await server.Client.CallToolAsTaskAsync(Call("run_failing_job"), TestContext.Current.CancellationToken);

        var failed = Assert.IsType<FailedTaskResult>(await WaitForAsync(server.Client, created.TaskCreated!.TaskId, McpTaskStatus.Failed));
        Assert.Equal("The job's data source is unavailable.", failed.Error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Cancel_StopsARunningTask()
    {
        ProtocolRevision.RequireModern("the io.modelcontextprotocol/tasks extension");
        await using var server = await ShowcaseServer.StartAsync(Settings(stepDelayMs: 1000));
        var ct = TestContext.Current.CancellationToken;

        var created = await server.Client.CallToolAsTaskAsync(
            Call("generate_report", new() { ["topic"] = Json("tides"), ["sections"] = Json(10) }), ct);
        await server.Client.CancelTaskAsync(created.TaskCreated!.TaskId, ct);

        Assert.IsType<CancelledTaskResult>(await WaitForAsync(server.Client, created.TaskCreated.TaskId, McpTaskStatus.Cancelled));
    }

    [Fact]
    public async Task Restart_KeepsFinishedTasks_AndFailsInterruptedOnes()
    {
        ProtocolRevision.RequireModern("the io.modelcontextprotocol/tasks extension");
        var ct = TestContext.Current.CancellationToken;
        string finishedId, interruptedId;

        await using (var first = await ShowcaseServer.StartAsync(Settings()))
        {
            var finished = await first.Client.CallToolAsTaskAsync(Call("generate_report", new() { ["topic"] = Json("tides"), ["sections"] = Json(1) }), ct);
            finishedId = finished.TaskCreated!.TaskId;
            await WaitForAsync(first.Client, finishedId, McpTaskStatus.Completed);

            // This one waits for an answer that never comes before the server stops.
            var waiting = await first.Client.CallToolAsTaskAsync(Call("approve_deployment", new() { ["environment"] = Json("prod") }), ct);
            interruptedId = waiting.TaskCreated!.TaskId;
            await WaitForAsync(first.Client, interruptedId, McpTaskStatus.InputRequired);
        }

        await using var second = await ShowcaseServer.StartAsync(Settings());

        var kept = await second.Client.GetTaskAsync(finishedId, ct);
        Assert.Contains("## Section 1", Assert.IsType<TextContentBlock>(Assert.Single(ToolResult(kept).Content)).Text);

        var interrupted = Assert.IsType<FailedTaskResult>(await second.Client.GetTaskAsync(interruptedId, ct));
        Assert.Equal(SqliteMcpTaskStore.InterruptedMessage, interrupted.Error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task UnknownTask_IsAnInvalidParamsError()
    {
        ProtocolRevision.RequireModern("the io.modelcontextprotocol/tasks extension");
        await using var server = await ShowcaseServer.StartAsync(Settings());

        var error = await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.GetTaskAsync("task_missing", TestContext.Current.CancellationToken).AsTask());
        Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
    }
}
