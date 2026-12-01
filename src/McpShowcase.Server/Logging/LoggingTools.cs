// MCP logging is deprecated in 2026-07-28 (SEP-2577); this feature demonstrates it on purpose.
#pragma warning disable MCP9005

using System.ComponentModel;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Logging;

[McpServerToolType]
public sealed class LoggingTools
{
    public const string Category = "McpShowcase.Import";

    [McpServerTool(Name = "import_records")]
    [Description("Imports synthetic records and logs as it goes: debug for each record, warning for each skipped record (every third one has no email), and info for the summary. Log lines go to the server's logs and, if the client asked for them, to the client.")]
    public static async Task<string> ImportRecords(
        RequestContext<CallToolRequestParams> request,
        ILoggerFactory loggerFactory,
        [Description("How many records to import (1-50).")] int count = 6)
    {
        count = Math.Clamp(count, 1, 50);
        var log = ClientLogger.For(request, loggerFactory.CreateLogger(Category), Category);

        var skipped = 0;
        for (var i = 1; i <= count; i++)
        {
            if (i % 3 == 0)
            {
                skipped++;
                log.LogWarning("Skipped record {Record}: it has no email address.", i);
            }
            else
            {
                log.LogDebug("Imported record {Record}.", i);
            }
        }

        log.LogInformation("Import finished: {Imported} imported, {Skipped} skipped.", count - skipped, skipped);
        await log.FlushAsync();
        var level = log.ClientLevel is { } l ? $"'{l.ToString().ToLowerInvariant()}' and above were" : "none were";
        return $"Imported {count - skipped} of {count} record(s); {skipped} skipped. Log notifications: {level} sent to this client.";
    }
}
