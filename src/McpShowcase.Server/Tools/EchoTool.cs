using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Tools;

[McpServerToolType]
public sealed class EchoTool
{
    [McpServerTool(Name = "echo", ReadOnly = true, Idempotent = true), Description("Echoes the message back to the caller.")]
    public static string Echo([Description("Text to echo.")] string message) => message;
}
