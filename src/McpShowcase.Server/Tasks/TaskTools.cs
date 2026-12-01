using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static ModelContextProtocol.Protocol.ElicitRequestParams;

namespace McpShowcase.Server.Tasks;

/// <summary>
/// Three tools that show each way a task can end: <c>completed</c>, <c>input_required</c> then <c>completed</c>,
/// and <c>failed</c>. Any of them reaches <c>cancelled</c> through <c>tasks/cancel</c>.
/// </summary>
[McpServerToolType]
public sealed class TaskTools(TaskToolSettings settings)
{
    public const string ApprovalKey = "approval";

    /// <summary>Which tools may run as tasks. Everything else in the server stays synchronous.</summary>
    public static McpTaskExecutionMode ExecutionMode(string? toolName) => toolName switch
    {
        "generate_report" or "run_failing_job" => McpTaskExecutionMode.Optional,
        "approve_deployment" => McpTaskExecutionMode.Required,
        _ => McpTaskExecutionMode.Synchronous,
    };

    [McpServerTool(Name = "generate_report", ReadOnly = true, Idempotent = true)]
    [Description("Writes a report on a topic, one section at a time. Takes about a second per section, so clients that support MCP tasks run it in the background.")]
    public async Task<string> GenerateReport(
        [Description("What the report is about.")] string topic,
        CancellationToken cancellationToken,
        [Description("Number of sections, 1-10.")] int sections = 3)
    {
        if (sections is < 1 or > 10)
        {
            throw new McpException("sections must be between 1 and 10.");
        }

        var lines = new List<string> { $"# Report: {topic}" };
        for (var i = 1; i <= sections; i++)
        {
            await Task.Delay(settings.StepDelay, cancellationToken);
            lines.Add($"## Section {i}\nFindings for part {i} of {sections} on {topic}.");
        }

        return string.Join("\n\n", lines);
    }

    [McpServerTool(Name = "approve_deployment", Destructive = false)]
    [Description("Asks the user to approve a (pretend) deployment, then reports the decision. Runs only as an MCP task; the approval question reaches the user through the task's input_required status.")]
    public static async Task<string> ApproveDeployment(
        McpServer server,
        [Description("Target environment, for example staging or production.")] string environment,
        CancellationToken cancellationToken)
    {
        // Inside a task, this doesn't send elicitation/create. The Tasks extension parks the request on the task
        // (status input_required) until the client answers it with tasks/update.
#pragma warning disable MCP9005
        var answer = await server.ElicitAsync(
            new ElicitRequestParams
            {
                Mode = "form",
                Message = $"Deploy to {environment}?",
                RequestedSchema = new RequestSchema
                {
                    Properties = new Dictionary<string, PrimitiveSchemaDefinition>
                    {
                        ["approve"] = new BooleanSchema { Title = $"Approve the deployment to {environment}" },
                    },
                    Required = ["approve"],
                },
            },
            cancellationToken);
#pragma warning restore MCP9005

        return answer.IsAccepted && answer.Content?.TryGetValue("approve", out var approve) == true && approve.ValueKind == System.Text.Json.JsonValueKind.True
            ? $"Deployment to {environment} approved. (Nothing was actually deployed.)"
            : $"Deployment to {environment} was not approved.";
    }

    [McpServerTool(Name = "run_failing_job", ReadOnly = true, Idempotent = true)]
    [Description("Starts a job that always fails with a protocol error, to show how a failed MCP task looks to the client.")]
    public async Task<string> RunFailingJob(CancellationToken cancellationToken)
    {
        await Task.Delay(settings.StepDelay, cancellationToken);

        // A protocol error becomes a failed task. A tool error (isError) would count as a completed task.
        throw new McpProtocolException("The job's data source is unavailable.", McpErrorCode.InternalError);
    }
}
