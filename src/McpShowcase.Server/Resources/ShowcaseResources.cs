using Microsoft.Extensions.DependencyInjection;
using McpShowcase.Server.Filters;
using McpShowcase.Server.Tools;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Resources;

/// <summary>
/// Resources built with <see cref="McpServerResource.Create(Delegate, McpServerResourceCreateOptions?)"/> so they can
/// carry annotations, which <see cref="McpServerResourceAttribute"/> doesn't expose.
/// </summary>
public static class ShowcaseResources
{
    public const string GuideUri = "showcase://guide";
    public const string LogoUri = "showcase://logo.png";
    public const string MeUri = "showcase://me";
    public const string NotesTemplate = "showcase://notes/{id}";

    private static readonly DateTimeOffset Published = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    public static IEnumerable<McpServerResource> Create()
    {
        var guide = McpServerResource.Create(
            () => new TextResourceContents
            {
                Uri = GuideUri,
                MimeType = "text/markdown",
                Text = "# Showcase guide\n\n- `showcase://about`: what this server is\n- `showcase://logo.png`: a binary resource\n- `showcase://notes/{id}`: notes (`welcome`, `todo`); change one with `update_note`\n",
            },
            new() { UriTemplate = GuideUri, Name = "guide", Title = "Showcase guide", MimeType = "text/markdown", Description = "A short tour of this server's resources. Meant for both the user and the model." });
        guide.ProtocolResource!.Annotations = new() { Audience = [Role.User, Role.Assistant], Priority = 0.9f, LastModified = Published };

        var logo = McpServerResource.Create(
            () => BlobResourceContents.FromBytes(ContentTools.SamplePng, LogoUri, "image/png"),
            new() { UriTemplate = LogoUri, Name = "logo", Title = "Showcase logo", MimeType = "image/png", Description = "A small PNG, as a binary (blob) resource. Meant for the user." });
        logo.ProtocolResource!.Annotations = new() { Audience = [Role.User], Priority = 0.2f, LastModified = Published };

        var notes = McpServerResource.Create(
            (RequestContext<ReadResourceRequestParams> request, string id) =>
                request.Services!.GetRequiredService<NoteStore>().TryGet(id, out var note)
                    ? new TextResourceContents { Uri = NoteStore.UriFor(id), MimeType = "text/markdown", Text = note.Text }
                    : throw NotFound(request, NoteStore.UriFor(id)),
            new() { UriTemplate = NotesTemplate, Name = "note", Title = "Note", MimeType = "text/markdown", Description = "A note by ID (welcome or todo). Subscribe to get told when update_note changes it." });
        notes.ProtocolResourceTemplate.Annotations = new() { Audience = [Role.Assistant], Priority = 0.5f };

        var me = McpServerResource.Create(
            (RequestContext<ReadResourceRequestParams> request) => new TextResourceContents
            {
                Uri = MeUri,
                MimeType = "text/plain",
                Text = $"You are {FiltersFeature.UserOf(request.User)}.",
            },
            new() { UriTemplate = MeUri, Name = "me", Title = "Who am I", MimeType = "text/plain", Description = "The calling user's identity. Varies per user, so the Caching feature marks it cacheScope: private." });

        return [guide, logo, notes, me];
    }

    /// <summary>
    /// "Resource not found": <c>-32602</c> (invalid params) in <c>2026-07-28</c>, <c>-32002</c> before it. Matches
    /// what the SDK returns for a URI that no resource matches.
    /// </summary>
    public static McpProtocolException NotFound<TParams>(RequestContext<TParams> request, string uri)
    {
        var version = request.JsonRpcRequest.Context?.ProtocolVersion ?? request.Server.NegotiatedProtocolVersion;
        var code = string.CompareOrdinal(version, "2026-07-28") >= 0 ? McpErrorCode.InvalidParams : McpErrorCode.ResourceNotFound;
        return new McpProtocolException($"Resource not found: '{uri}'", code);
    }
}
