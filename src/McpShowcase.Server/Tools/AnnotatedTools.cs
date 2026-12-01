using System.Collections.Concurrent;
using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Tools;

/// <summary>Tools whose behavior hints (annotations) differ, so clients can treat them differently.</summary>
[McpServerToolType]
public sealed class AnnotatedTools
{
    private static readonly ConcurrentDictionary<string, string> Notes = new(StringComparer.Ordinal);

    [McpServerTool(Name = "list_notes", Title = "List notes", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the in-memory notes. Read-only.")]
    public static string[] ListNotes() => Notes.Keys.Order(StringComparer.Ordinal).ToArray();

    [McpServerTool(Name = "save_note", Title = "Save note", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Creates or overwrites an in-memory note. Saving the same note twice has no extra effect.")]
    public static string SaveNote([Description("Note name.")] string name, [Description("Note text.")] string text)
    {
        Notes[name] = text;
        return $"Saved '{name}'.";
    }

    [McpServerTool(Name = "delete_all_notes", Title = "Delete all notes", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Deletes every in-memory note. Destructive.")]
    public static string DeleteAllNotes()
    {
        var count = Notes.Count;
        Notes.Clear();
        return $"Deleted {count} note(s).";
    }

    [McpServerTool(Name = "roll_dice", Title = "Roll dice", ReadOnly = true, Idempotent = false, OpenWorld = true)]
    [Description("Rolls dice. Not idempotent, and stands in for a tool that touches the outside world.")]
    public static int[] RollDice([Description("Number of six-sided dice (1-10).")] int count = 1) =>
        Enumerable.Range(0, Math.Clamp(count, 1, 10)).Select(_ => Random.Shared.Next(1, 7)).ToArray();
}
