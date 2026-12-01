using System.Diagnostics;

namespace McpShowcase.Server.Headers;

/// <summary>
/// Reads the standard <c>Mcp-Method</c> / <c>Mcp-Name</c> headers before the MCP endpoint parses the body,
/// logging them and tagging the current activity. This is what a gateway or proxy can see without JSON parsing.
/// </summary>
public static class McpRequestHeaderLogging
{
    // Header names from the 2026-07-28 Streamable HTTP transport (SDK 2.4.0 keeps its constants internal).
    public const string MethodHeader = "Mcp-Method";
    public const string NameHeader = "Mcp-Name";
    public const string ParamPrefix = "Mcp-Param-";

    public static IApplicationBuilder UseMcpRequestHeaderLogging(this IApplicationBuilder app)
    {
        var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("McpShowcase.Headers");

        return app.Use(async (context, next) =>
        {
            var method = context.Request.Headers[MethodHeader].ToString();
            if (method.Length > 0)
            {
                var name = context.Request.Headers[NameHeader].ToString();
                var paramHeaders = context.Request.Headers
                    .Where(h => h.Key.StartsWith(ParamPrefix, StringComparison.OrdinalIgnoreCase))
                    .Select(h => $"{h.Key}={h.Value}");

                Activity.Current?.SetTag("mcp.method", method);
                if (name.Length > 0)
                {
                    Activity.Current?.SetTag("mcp.name", name);
                }

                logger.LogInformation("MCP request {McpMethod} {McpName} {McpParamHeaders}", method, name, string.Join(", ", paramHeaders));
            }

            await next(context);
        });
    }
}
