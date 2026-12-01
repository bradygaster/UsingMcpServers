using System.ComponentModel;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Filters;

public sealed record Identity(string User, bool IsAuthenticated, IReadOnlyList<string> Roles);

[McpServerToolType]
public sealed class IdentityTools
{
    public const string AdminRole = "admin";

    [McpServerTool(Name = "whoami", ReadOnly = true, UseStructuredContent = true)]
    [Description("Returns the identity the server sees for the caller: subject, whether the caller is authenticated, and roles.")]
    public static Identity WhoAmI(RequestContext<CallToolRequestParams> context) => new(
        FiltersFeature.UserOf(context.User),
        context.User?.Identity?.IsAuthenticated == true,
        [.. context.User?.FindAll("role").Select(c => c.Value) ?? []]);

    [McpServerTool(Name = "admin_report", ReadOnly = true)]
    [Authorize(Roles = AdminRole)]
    [Description("Returns an operational summary. Only callers with the admin role can see or call this tool.")]
    public static string AdminReport() => "All systems nominal. 0 open incidents.";
}
