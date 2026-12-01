using System.Text.Json;
using McpShowcase.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace McpShowcase.Server.Schemas;

public sealed class SchemasFeature : IShowcaseFeature
{
    // Models don't reliably put a polymorphic discriminator ("kind") first, which System.Text.Json requires by default.
    private static readonly JsonSerializerOptions SerializerOptions =
        new(McpJsonUtilities.DefaultOptions) { AllowOutOfOrderMetadataProperties = true };

    public string Name => "Schemas";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithTools<ShipmentTools>(SerializerOptions)
            .WithTools([RoutePackageTool.Create()]);
}
