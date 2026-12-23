using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DssHarness.Core.Json;

namespace DssHarness.Core.Output;

/// <summary>
/// A list a record keeps that a document leaves out where it is empty (<see cref="ReportJson.Options"/>), as a member that is
/// null is: its reader reads it so.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class LeftOutWhereEmptyAttribute : Attribute;

/// <summary>
/// How every command's <c>--json</c> document is written: a ledger, the legs, the tools, the anchors, the worktrees and
/// the orchestrators. One set of options, so no two documents can come to be written by different rules.
/// </summary>
/// <remarks>
/// Indented, camelCase, without the members that are null, and with paths, names, statuses and cells written as they
/// are: they hold backslashes, emoji and any text, and escaping them would make the document unreadable to a person for
/// no benefit to a parser.
/// </remarks>
public static class ReportJson
{
    /// <summary>The options a document is written with.</summary>
    /// <remarks>At any depth (<see cref="JsonDepth"/>): a document is never refused for how deep what it carries is nested.</remarks>
    public static JsonSerializerOptions Options { get; } = JsonDepth.Serializer(new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { LeaveOutEmpty } },
    });

    /// <summary>Leaves out each list its record marks (<see cref="LeftOutWhereEmptyAttribute"/>) where it is empty.</summary>
    private static void LeaveOutEmpty(JsonTypeInfo type)
    {
        foreach (var property in type.Properties.Where(property => property.AttributeProvider?.IsDefined(typeof(LeftOutWhereEmptyAttribute), inherit: false) == true))
        {
            property.ShouldSerialize = (_, value) => value is System.Collections.ICollection { Count: > 0 };
        }
    }

    /// <summary>
    /// The same, one object to a line: a record a run appends as it goes, each line in the shape a document gives the same
    /// object (<see cref="Execution.LedgerReport.OutageJson"/>).
    /// </summary>
    public static JsonSerializerOptions LineOptions { get; } = new(Options) { WriteIndented = false };

    /// <summary>
    /// The document a command whose document carries the code it exits with and the line it ends on only where it stops -
    /// list-orchestrator, list-worktree, legs, install-missing-tools, check-ci-legs, check-anchor-citations,
    /// check-anchor-balance, fix-line-endings, up and down - answers with where it stops before it has anything of its own to say:
    /// that code and that line, then the document's own members, as <paramref name="empty"/> holds them holding nothing.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    /// <param name="empty">The command's own document, holding nothing.</param>
    public static string Stopped(int exitCode, string summary, JsonObject empty)
    {
        ArgumentNullException.ThrowIfNull(empty);

        var document = new JsonObject { ["exitCode"] = exitCode, ["summary"] = summary };

        foreach (var (member, value) in empty)
        {
            document[member] = value?.DeepClone();
        }

        return document.ToJsonString(Options);
    }
}
