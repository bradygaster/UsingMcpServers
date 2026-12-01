// This demo intentionally uses the deprecated roots APIs (SEP-2577) to show how clients still handle them.
#pragma warning disable MCP9005
using System.ComponentModel;
using McpShowcase.Server.Mrtr;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Roots;

/// <summary>
/// Roots are deprecated in <c>2026-07-28</c> (SEP-2577). <c>count_files_in_roots</c> asks the client for its roots (an MRTR
/// <c>inputRequests</c> entry on <c>2026-07-28</c>, a nested <c>roots/list</c> on <c>2025-11-25</c>). <c>count_files_in_directory</c>
/// is the recommended migration: the directory is an ordinary tool parameter the model fills in.
/// Both report only entry counts, never file names.
/// </summary>
[McpServerToolType]
public sealed class RootsTools
{
    public const string RootsKey = "roots";

    [McpServerTool(Name = "count_files_in_roots", ReadOnly = true)]
    [Description("Asks the client for its workspace roots (deprecated in 2026-07-28) and counts the top-level entries in each one.")]
    public static async Task<string> CountFilesInRoots(
        RequestContext<CallToolRequestParams> request,
        RequestStateProtector protector,
        CancellationToken cancellationToken)
    {
        if (request.Server.ClientCapabilities?.Roots is null)
        {
            throw new McpException("This client doesn't support roots. Try count_files_in_directory with an explicit directory.");
        }

        if (!request.Server.IsMrtrSupported)
        {
            return Describe((await request.Server.RequestRootsAsync(new ListRootsRequestParams(), cancellationToken)).Roots);
        }

        var binding = MrtrBinding.For(request.User, request.Params);
        if (request.Params?.RequestState is { } requestState)
        {
            protector.Unprotect(binding, requestState);
            if (request.Params.InputResponses?.TryGetValue(RootsKey, out var response) == true)
            {
                var result = response.Deserialize(InputResponse.ListRootsResultJsonTypeInfo)
                    ?? throw new McpProtocolException($"inputResponses['{RootsKey}'] is not a roots result.", McpErrorCode.InvalidParams);
                return Describe(result.Roots);
            }
        }

        throw new InputRequiredException(
            new Dictionary<string, InputRequest> { [RootsKey] = InputRequest.ForRootsList(new ListRootsRequestParams()) },
            protector.Protect(binding, new MrtrState(1, [])));
    }

    [McpServerTool(Name = "count_files_in_directory", ReadOnly = true)]
    [Description("Counts the top-level entries in a directory on the server's machine.")]
    public static string CountFilesInDirectory(
        [Description("Absolute path of the directory, for example the user's current project folder.")] string directory)
    {
        if (!Path.IsPathFullyQualified(directory))
        {
            throw new McpException($"'{directory}' is not an absolute path. Pass the full path of the directory.");
        }

        return $"{directory}: {Count(directory)}";
    }

    private static string Describe(IList<Root> roots)
    {
        if (roots.Count == 0)
        {
            return "The client reported no roots.";
        }

        return $"The client reported {roots.Count} root(s):\n" + string.Join("\n", roots.Select(root =>
        {
            var label = root.Name is { Length: > 0 } name ? $"{name} ({root.Uri})" : root.Uri;
            return Uri.TryCreate(root.Uri, UriKind.Absolute, out var uri) && uri.IsFile
                ? $"- {label}: {Count(uri.LocalPath)}"
                : $"- {label}: not a file:// root, skipped";
        }));
    }

    private static string Count(string path)
    {
        if (!Directory.Exists(path))
        {
            return "not found on the server";
        }

        try
        {
            var entries = new DirectoryInfo(path).EnumerateFileSystemInfos().ToList();
            var directories = entries.Count(e => e is DirectoryInfo);
            return $"{entries.Count - directories} file(s), {directories} folder(s)";
        }
        catch (UnauthorizedAccessException)
        {
            return "not readable by the server";
        }
    }
}
