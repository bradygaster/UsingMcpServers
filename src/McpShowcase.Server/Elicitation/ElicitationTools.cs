using System.ComponentModel;
using System.Text.Json;
using McpShowcase.Server.Mrtr;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static ModelContextProtocol.Protocol.ElicitRequestParams;

namespace McpShowcase.Server.Elicitation;

/// <summary>
/// Elicitation in both modes. On <c>2026-07-28</c> it travels through MRTR (<c>input_required</c>, then a retry with
/// <c>inputResponses</c>); on <c>2025-11-25</c> the form tool falls back to a server-to-client <c>elicitation/create</c>.
/// </summary>
[McpServerToolType]
public sealed class ElicitationTools
{
    public const string FormKey = "registration";
    public const string ConnectKey = "connect";
    public const int MaxConnectAttempts = 3;

    [McpServerTool(Name = "register_attendee")]
    [Description("Registers someone for an event. Shows the user one form with text, number, boolean, single-select and multi-select fields.")]
    public static async Task<string> RegisterAttendee(
        RequestContext<CallToolRequestParams> request,
        RequestStateProtector protector,
        [Description("Event name.")] string eventName,
        CancellationToken cancellationToken)
    {
        if (request.Server.ClientCapabilities?.Elicitation is not { } elicitation || (elicitation.Form is null && elicitation.Url is not null))
        {
            throw new McpException("This tool shows a form, which needs a client that supports form elicitation.");
        }

        if (!request.Server.IsMrtrSupported)
        {
            // 2025-11-25: the server sends elicitation/create and waits for the answer on the same tools/call.
            var legacy = await request.Server.ElicitAsync(RegistrationForm(eventName, problems: []), cancellationToken);
            return Complete(eventName, legacy, out var legacyProblems)
                ?? $"The form had problems: {string.Join("; ", legacyProblems)}. Nothing was registered.";
        }

        var binding = MrtrBinding.For(request.User, request.Params);
        if (request.Params?.RequestState is { } requestState)
        {
            protector.Unprotect(binding, requestState);
        }

        var problems = new List<string>();
        if (request.Params?.InputResponses?.TryGetValue(FormKey, out var response) == true)
        {
            var result = response.Deserialize(InputResponse.ElicitResultJsonTypeInfo)
                ?? throw new McpProtocolException($"inputResponses['{FormKey}'] is not an elicitation result.", McpErrorCode.InvalidParams);
            if (Complete(eventName, result, out problems) is { } done)
            {
                return done;
            }
        }

        // First round, or the answers didn't validate: ask (again), listing what to fix.
        throw new InputRequiredException(
            new Dictionary<string, InputRequest> { [FormKey] = InputRequest.ForElicitation(RegistrationForm(eventName, problems)) },
            protector.Protect(binding, new MrtrState(1, [])));
    }

    [McpServerTool(Name = "connect_account")]
    [Description("Connects a (synthetic) third-party account. Sends the user to a browser page to finish, so credentials never pass through the client.")]
    public static string ConnectAccount(
        RequestContext<CallToolRequestParams> request,
        RequestStateProtector protector,
        OutOfBandConnections connections,
        IHttpContextAccessor http,
        IConfiguration configuration,
        [Description("Service to connect, for example 'Contoso Calendar'.")] string service)
    {
        if (!request.Server.IsMrtrSupported || request.Server.ClientCapabilities?.Elicitation?.Url is null)
        {
            // URL mode needs a completion signal. 2026-07-28 removed notifications/elicitation/complete in favor of
            // the MRTR retry, so this demo only offers URL mode to MRTR clients that declared elicitation.url.
            throw new McpException("This tool needs a client that supports multi round-trip requests (2026-07-28) and URL-mode elicitation.");
        }

        var binding = MrtrBinding.For(request.User, request.Params);
        var state = request.Params?.RequestState is { } requestState ? protector.Unprotect(binding, requestState) : null;

        if (state is null)
        {
            var id = connections.Start(service);
            throw AskToVisit(service, id, attempt: 1, $"Open the page to connect {service}.");
        }

        var connectionId = state.Values["connection"];
        if (request.Params?.InputResponses?.TryGetValue(ConnectKey, out var response) == true
            && response.Deserialize(InputResponse.ElicitResultJsonTypeInfo) is { IsAccepted: false } refused)
        {
            return $"The user chose '{refused.Action}'. {service} was not connected.";
        }

        // Accepting a URL elicitation only means the user agreed to open the page. Completion is checked here, on retry.
        if (connections.IsCompleted(connectionId))
        {
            return $"Connected {service}.";
        }

        return state.Step < MaxConnectAttempts
            ? throw AskToVisit(service, connectionId, state.Step + 1, $"The {service} page hasn't been completed yet. Finish it, then continue.")
            : $"The {service} page still hasn't been completed after {MaxConnectAttempts} attempts. {service} was not connected.";

        InputRequiredException AskToVisit(string service, string id, int attempt, string message) => new(
            new Dictionary<string, InputRequest>
            {
                [ConnectKey] = InputRequest.ForElicitation(new ElicitRequestParams
                {
                    Mode = "url",
                    Message = message,
                    Url = $"{BaseUrl(http, configuration)}{OutOfBandConnectionPages.PathPrefix}{id}",
                }),
            },
            protector.Protect(binding, new MrtrState(attempt, new() { ["connection"] = id })));
    }

    private static string BaseUrl(IHttpContextAccessor http, IConfiguration configuration)
    {
        // Behind a Dev Tunnel or reverse proxy, set Elicitation:PublicBaseUrl to the address the user's browser can reach.
        if (configuration["Elicitation:PublicBaseUrl"] is { Length: > 0 } configured)
        {
            return configured.TrimEnd('/');
        }

        var current = http.HttpContext?.Request
            ?? throw new McpException("URL-mode elicitation needs the HTTP transport, or Elicitation:PublicBaseUrl to be set.");
        return $"{current.Scheme}://{current.Host}{current.PathBase}";
    }

    private static ElicitRequestParams RegistrationForm(string eventName, IReadOnlyList<string> problems) => new()
    {
        Mode = "form",
        Message = problems.Count == 0
            ? $"Register for {eventName}."
            : $"Register for {eventName}. Please fix: {string.Join("; ", problems)}.",
        RequestedSchema = new RequestSchema
        {
            Properties = new Dictionary<string, PrimitiveSchemaDefinition>
            {
                ["name"] = new StringSchema { Title = "Full name", MinLength = 2, MaxLength = 60 },
                ["email"] = new StringSchema { Title = "Email", Format = "email" },
                ["guests"] = new NumberSchema { Type = "integer", Title = "Guests", Description = "Additional guests (0-4).", Minimum = 0, Maximum = 4, Default = 0 },
                ["ticket"] = new TitledSingleSelectEnumSchema
                {
                    Title = "Ticket",
                    OneOf = [new() { Const = "general", Title = "General admission" }, new() { Const = "vip", Title = "VIP (front rows)" }],
                    Default = "general",
                },
                ["shirt"] = new UntitledSingleSelectEnumSchema { Title = "T-shirt size", Enum = ["S", "M", "L", "XL"] },
                ["sessions"] = new TitledMultiSelectEnumSchema
                {
                    Title = "Sessions",
                    Description = "Pick one to three.",
                    MinItems = 1,
                    MaxItems = 3,
                    Items = new TitledEnumItemsSchema
                    {
                        AnyOf =
                        [
                            new() { Const = "keynote", Title = "Keynote" },
                            new() { Const = "mcp", Title = "Building MCP servers" },
                            new() { Const = "agents", Title = "Agents in practice" },
                            new() { Const = "security", Title = "Securing tools" },
                        ],
                    },
                    Default = ["keynote"],
                },
                ["dietary"] = new UntitledMultiSelectEnumSchema
                {
                    Title = "Dietary needs",
                    Items = new UntitledEnumItemsSchema { Enum = ["vegetarian", "vegan", "gluten-free", "nut-free"] },
                },
                ["newsletter"] = new BooleanSchema { Title = "Send me the newsletter", Default = false },
            },
            Required = ["name", "email", "ticket", "sessions"],
        },
    };

    /// <summary>Returns the final message, or null with <paramref name="problems"/> when the answers need fixing.</summary>
    private static string? Complete(string eventName, ElicitResult result, out List<string> problems)
    {
        problems = [];
        if (!result.IsAccepted)
        {
            return $"The user chose '{result.Action}'. Nothing was registered for {eventName}.";
        }

        // Clients should validate, but the server can't rely on it. Fill in schema defaults for omitted optional fields.
        var content = WithDefaults(RegistrationForm(eventName, []), result.Content);
        var name = String(content, "name", problems, required: true);
        var email = String(content, "email", problems, required: true);
        var ticket = String(content, "ticket", problems, required: true);
        var shirt = String(content, "shirt", problems, required: false);
        var sessions = Strings(content, "sessions", problems);
        var dietary = Strings(content, "dietary", problems);

        if (name is { Length: < 2 or > 60 })
        {
            problems.Add("name must be 2-60 characters");
        }

        if (email is not null && (email.IndexOf('@') is var at && (at < 1 || at == email.Length - 1)))
        {
            problems.Add("email must be an email address");
        }

        var guests = 0;
        if (content.TryGetValue("guests", out var g) && !(g.ValueKind == JsonValueKind.Number && g.TryGetInt32(out guests) && guests is >= 0 and <= 4))
        {
            problems.Add("guests must be a whole number from 0 to 4");
        }

        if (ticket is not null and not ("general" or "vip"))
        {
            problems.Add("ticket must be general or vip");
        }

        if (shirt is not null and not ("S" or "M" or "L" or "XL"))
        {
            problems.Add("shirt must be S, M, L or XL");
        }

        if (sessions is null or { Count: < 1 or > 3 } || sessions?.Except(["keynote", "mcp", "agents", "security"]).Any() == true)
        {
            problems.Add("pick one to three listed sessions");
        }

        if (dietary?.Except(["vegetarian", "vegan", "gluten-free", "nut-free"]).Any() == true)
        {
            problems.Add("dietary needs must come from the list");
        }

        var newsletter = content.TryGetValue("newsletter", out var n) && n.ValueKind == JsonValueKind.True;
        if (content.TryGetValue("newsletter", out n) && n.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            problems.Add("newsletter must be true or false");
        }

        if (problems.Count > 0)
        {
            return null;
        }

        return $"Registered {name} <{email}> for {eventName}: ticket={ticket}, guests={guests}, shirt={shirt ?? "none"}, " +
            $"sessions=[{string.Join(", ", sessions!)}], dietary=[{string.Join(", ", dietary ?? [])}], newsletter={newsletter.ToString().ToLowerInvariant()}.";
    }

    private static Dictionary<string, JsonElement> WithDefaults(ElicitRequestParams form, IDictionary<string, JsonElement>? content)
    {
        var merged = new Dictionary<string, JsonElement>(content ?? new Dictionary<string, JsonElement>());
        foreach (var (key, schema) in form.RequestedSchema!.Properties)
        {
            if (!merged.ContainsKey(key)
                && JsonSerializer.SerializeToElement(schema, McpJsonUtilities.DefaultOptions).TryGetProperty("default", out var fallback))
            {
                merged[key] = fallback;
            }
        }

        return merged;
    }

    private static string? String(IDictionary<string, JsonElement> content, string key, List<string> problems, bool required)
    {
        if (!content.TryGetValue(key, out var value))
        {
            if (required)
            {
                problems.Add($"{key} is required");
            }

            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            problems.Add($"{key} must be text");
            return null;
        }

        return value.GetString();
    }

    private static List<string>? Strings(IDictionary<string, JsonElement> content, string key, List<string> problems)
    {
        if (!content.TryGetValue(key, out var value))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String))
        {
            problems.Add($"{key} must be a list of choices");
            return null;
        }

        return value.EnumerateArray().Select(v => v.GetString()!).ToList();
    }
}
