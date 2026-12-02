using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static ModelContextProtocol.Protocol.ElicitRequestParams;

namespace McpShowcase.Server.Mrtr;

/// <summary>
/// Multi Round-Trip Requests (SEP-2322) the stateless way: each round throws <see cref="InputRequiredException"/>
/// with <c>inputRequests</c> and a protected <c>requestState</c>, and the client retries the original
/// <c>tools/call</c> with <c>inputResponses</c>. No handler stays alive between rounds.
/// </summary>
[McpServerToolType]
public sealed class MrtrTools
{
    public const string SeatingKey = "seating";
    public const string ConfirmKey = "confirm";
    public const string NameKey = "name";

    private static readonly string[] SeatingOptions = ["indoor", "outdoor", "bar"];

    [McpServerTool(Name = "book_table")]
    [Description("Books a restaurant table. Asks the user for a seating choice and a confirmation in a single round of input.")]
    public static string BookTable(
        RequestContext<CallToolRequestParams> request,
        RequestStateProtector protector,
        ILogger<MrtrTools> logger,
        [Description("Restaurant name.")] string restaurant,
        [Description("Number of guests (1-12).")] int partySize)
    {
        EnsureSupported(request);
        LogRound(logger, request);
        var binding = MrtrBinding.For(request.User, request.Params);
        var state = Restore(request, protector, binding) ?? new MrtrState(1, []);
        var responses = request.Params?.InputResponses;

        if (TryRead(responses, SeatingKey, out var seating) is { } seatingDeclined)
        {
            return seatingDeclined;
        }

        if (TryRead(responses, ConfirmKey, out var confirm) is { } confirmDeclined)
        {
            return confirmDeclined;
        }

        // Answers from an earlier round live in requestState; only ask for what's still missing.
        // Form validation is the client's job too, but the server can't trust it: check every answer against its schema.
        var chosenSeating = (seating is null ? null : ReadEnum(seating, SeatingKey, SeatingOptions)) ?? state.Values.GetValueOrDefault(SeatingKey);
        var confirmed = (confirm is null ? null : ReadBoolean(confirm, ConfirmKey).ToString()) ?? state.Values.GetValueOrDefault(ConfirmKey);

        var missing = new Dictionary<string, InputRequest>();
        if (chosenSeating is null)
        {
            missing[SeatingKey] = Form($"Where would you like to sit at {restaurant}?", SeatingKey,
                new UntitledSingleSelectEnumSchema { Title = "Seating", Enum = [.. SeatingOptions] });
        }

        if (confirmed is null)
        {
            missing[ConfirmKey] = Form($"Book a table for {partySize} at {restaurant}?", ConfirmKey,
                new BooleanSchema { Title = "Confirm booking" });
        }

        if (missing.Count > 0)
        {
            var values = new Dictionary<string, string>();
            if (chosenSeating is not null)
            {
                values[SeatingKey] = chosenSeating;
            }

            if (confirmed is not null)
            {
                values[ConfirmKey] = confirmed;
            }

            throw new InputRequiredException(missing, protector.Protect(binding, new MrtrState(1, values)));
        }

        return bool.Parse(confirmed!)
            ? $"Booked a table for {partySize} at {restaurant}, seating: {chosenSeating}."
            : $"Booking at {restaurant} was not confirmed. Nothing was booked.";
    }

    [McpServerTool(Name = "create_workspace")]
    [Description("Creates a workspace. Asks the user for a name, then asks them to confirm it in a second round.")]
    public static string CreateWorkspace(
        RequestContext<CallToolRequestParams> request,
        RequestStateProtector protector,
        ILogger<MrtrTools> logger,
        [Description("Region to create the workspace in.")] string region)
    {
        EnsureSupported(request);
        LogRound(logger, request);
        var binding = MrtrBinding.For(request.User, request.Params);
        var state = Restore(request, protector, binding);
        var responses = request.Params?.InputResponses;

        if (state is null || state.Step == 1)
        {
            if (TryRead(responses, NameKey, out var named) is { } declined)
            {
                return declined;
            }

            // Round 1: ask for a name. A retry that still lacks one is asked again rather than failed.
            if (state is null || named is null)
            {
                throw new InputRequiredException(
                    new Dictionary<string, InputRequest>
                    {
                        [NameKey] = Form($"Name the new workspace in {region}.", NameKey, new StringSchema { Title = "Workspace name", MinLength = 3, MaxLength = 40 }),
                    },
                    protector.Protect(binding, new MrtrState(1, [])));
            }

            // Round 2: the confirmation depends on round 1's answer, so it can't be asked up front.
            var name = ReadString(named, NameKey, minLength: 3, maxLength: 40);
            throw new InputRequiredException(
                new Dictionary<string, InputRequest>
                {
                    [ConfirmKey] = Form($"Create workspace '{name}' in {region}?", ConfirmKey, new BooleanSchema { Title = "Create workspace" }),
                },
                protector.Protect(binding, new MrtrState(2, new() { [NameKey] = name })));
        }

        var workspace = state.Values[NameKey];
        if (TryRead(responses, ConfirmKey, out var confirm) is { } cancelled)
        {
            return cancelled;
        }

        if (confirm is null)
        {
            throw new InputRequiredException(
                new Dictionary<string, InputRequest>
                {
                    [ConfirmKey] = Form($"Create workspace '{workspace}' in {region}?", ConfirmKey, new BooleanSchema { Title = "Create workspace" }),
                },
                protector.Protect(binding, state));
        }

        return ReadBoolean(confirm, ConfirmKey)
            ? $"Created workspace '{workspace}' in {region}."
            : $"Workspace '{workspace}' was not created.";
    }

    private static void EnsureSupported(RequestContext<CallToolRequestParams> request)
    {
        // Servers must not send elicitation inputRequests to clients that didn't declare elicitation.
        if (!request.Server.IsMrtrSupported || request.Server.ClientCapabilities?.Elicitation is null)
        {
            throw new McpException("This tool asks the user for input, which needs a client that supports multi round-trip requests (2026-07-28) and form elicitation.");
        }
    }

    private static void LogRound(ILogger logger, RequestContext<CallToolRequestParams> request)
    {
        var responses = request.Params?.InputResponses?.Select(r =>
            $"{r.Key}={r.Value.Deserialize(InputResponse.ElicitResultJsonTypeInfo)?.Action ?? "?"}") ?? [];
        logger.LogInformation("MRTR {Tool}: requestState={HasState} inputResponses=[{Responses}]",
            request.Params?.Name, request.Params?.RequestState is not null, string.Join(", ", responses));
    }

    private static MrtrState? Restore(RequestContext<CallToolRequestParams> request, RequestStateProtector protector, MrtrBinding binding) =>
        request.Params?.RequestState is { } requestState ? protector.Unprotect(binding, requestState) : null;

    /// <summary>Reads an accepted form response. Returns a final message if the user declined or cancelled.</summary>
    private static string? TryRead(IDictionary<string, InputResponse>? responses, string key, out IDictionary<string, JsonElement>? content)
    {
        content = null;
        if (responses is null || !responses.TryGetValue(key, out var response))
        {
            return null;
        }

        var result = response.Deserialize(InputResponse.ElicitResultJsonTypeInfo)
            ?? throw new McpProtocolException($"inputResponses['{key}'] is not an elicitation result.", McpErrorCode.InvalidParams);
        if (!result.IsAccepted)
        {
            return $"The user chose '{result.Action}' for '{key}'. Nothing was done.";
        }

        if (result.Content is null || !result.Content.ContainsKey(key))
        {
            throw new McpProtocolException($"inputResponses['{key}'] is missing '{key}'.", McpErrorCode.InvalidParams);
        }

        content = result.Content;
        return null;
    }

    private static string ReadEnum(IDictionary<string, JsonElement> content, string key, string[] allowed)
    {
        var value = content[key];
        if (value.ValueKind != JsonValueKind.String || !allowed.Contains(value.GetString()))
        {
            throw new McpException($"'{key}' must be one of: {string.Join(", ", allowed)}. Nothing was done.");
        }

        return value.GetString()!;
    }

    private static bool ReadBoolean(IDictionary<string, JsonElement> content, string key) => content[key].ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new McpException($"'{key}' must be true or false. Nothing was done."),
    };

    private static string ReadString(IDictionary<string, JsonElement> content, string key, int minLength, int maxLength)
    {
        var value = content[key];
        if (value.ValueKind != JsonValueKind.String || value.GetString()!.Length is var length && (length < minLength || length > maxLength))
        {
            throw new McpException($"'{key}' must be text of {minLength} to {maxLength} characters. Nothing was done.");
        }

        return value.GetString()!;
    }

    private static InputRequest Form(string message, string property, PrimitiveSchemaDefinition schema) =>
        InputRequest.ForElicitation(new ElicitRequestParams
        {
            Mode = "form",
            Message = message,
            RequestedSchema = new RequestSchema { Properties = new Dictionary<string, PrimitiveSchemaDefinition> { [property] = schema }, Required = [property] },
        });
}
