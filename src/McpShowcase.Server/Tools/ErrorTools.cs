using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Tools;

/// <summary>Contrasts tool execution errors (isError: true) with JSON-RPC protocol errors.</summary>
[McpServerToolType]
public sealed class ErrorTools
{
    [McpServerTool(Name = "divide", Title = "Divide", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Divides two numbers. Dividing by zero returns a tool execution error the model can read and correct.")]
    public static double Divide([Description("Dividend.")] double a, [Description("Divisor.")] double b) =>
        b == 0 ? throw new McpException("Cannot divide by zero. Choose a non-zero divisor.") : a / b;

    [McpServerTool(Name = "fail_with_protocol_error", Title = "Fail with protocol error", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Always fails with a JSON-RPC protocol error (-32602 invalid params) instead of a tool result.")]
    public static string FailWithProtocolError() =>
        throw new McpProtocolException("This tool always rejects its request at the protocol level.", McpErrorCode.InvalidParams);
}
