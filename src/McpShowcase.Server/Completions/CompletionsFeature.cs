using McpShowcase.Server.Features;
using McpShowcase.Server.Resources;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Completions;

/// <summary>
/// Answers <c>completion/complete</c> for the <c>code_review</c> prompt's arguments and the
/// <c>showcase://notes/{id}</c> resource template. Suggestions are filtered by prefix, case-insensitively.
/// </summary>
public sealed class CompletionsFeature : IShowcaseFeature
{
    public const int MaxValues = 100;

    public static readonly string[] Languages =
        ["c", "cpp", "csharp", "fsharp", "go", "java", "javascript", "kotlin", "python", "ruby", "rust", "swift", "typescript"];

    public static readonly string[] Focuses = ["correctness", "performance", "readability", "security", "testing"];

    public string Name => "Completions";

    public void Configure(IMcpServerBuilder mcp, IServiceCollection services) =>
        mcp.WithCompleteHandler((request, _) =>
        {
            if (request.Params is not { } p)
            {
                throw new McpProtocolException("Params are required.", McpErrorCode.InvalidParams);
            }

            IEnumerable<string> candidates = (p.Ref, p.Argument.Name) switch
            {
                (PromptReference { Name: "code_review" }, "language") => Languages,
                (PromptReference { Name: "code_review" }, "focus") => Focuses,
                (ResourceTemplateReference { Uri: ShowcaseResources.NotesTemplate }, "id") =>
                    request.Services!.GetService<NoteStore>()?.Ids ?? [],
                _ => [],
            };

            return ValueTask.FromResult(new CompleteResult { Completion = Filter(candidates, p.Argument.Value) });
        });

    public static Completion Filter(IEnumerable<string> candidates, string? prefix)
    {
        var matches = candidates.Where(c => c.StartsWith(prefix ?? "", StringComparison.OrdinalIgnoreCase)).ToList();

        // The spec caps a response at 100 values; Total and HasMore tell the client there are more.
        return new Completion { Values = [.. matches.Take(MaxValues)], Total = matches.Count, HasMore = matches.Count > MaxValues };
    }
}
