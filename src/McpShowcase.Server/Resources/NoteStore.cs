using System.Collections.Concurrent;

namespace McpShowcase.Server.Resources;

/// <summary>Synthetic notes behind the <c>showcase://notes/{id}</c> template. Server-wide, in memory.</summary>
public sealed class NoteStore
{
    private readonly ConcurrentDictionary<string, Note> _notes = new(StringComparer.Ordinal)
    {
        ["welcome"] = new("Welcome to the MCP showcase. Read showcase://guide for a tour.", DateTimeOffset.UnixEpoch),
        ["todo"] = new("- Try resources/read\n- Subscribe to this note\n- Call update_note", DateTimeOffset.UnixEpoch),
    };

    public static string UriFor(string id) => $"showcase://notes/{id}";

    public IReadOnlyCollection<string> Ids => [.. _notes.Keys.Order(StringComparer.Ordinal)];

    public bool TryGet(string id, out Note note) => _notes.TryGetValue(id, out note!);

    /// <summary>Replaces an existing note's text. Returns false if there's no such note.</summary>
    public bool TryUpdate(string id, string text, out Note updated)
    {
        updated = new Note(text, DateTimeOffset.UtcNow);
        while (_notes.TryGetValue(id, out var current))
        {
            if (_notes.TryUpdate(id, updated, current))
            {
                return true;
            }
        }

        return false;
    }

    public sealed record Note(string Text, DateTimeOffset LastModified);
}
