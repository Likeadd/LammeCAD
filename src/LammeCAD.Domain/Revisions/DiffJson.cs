using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Revisions;

/// <summary>Un côté d'une comparaison : <c>kind</c> « file », « revision » ou « current ».</summary>
public sealed record DiffSide(string Kind, string ContentSha256, string? Path = null, Guid? RevisionId = null, string? RevisionName = null);

/// <summary>Valeurs complètes (<see cref="DomainJson"/>) ajoutées aux entrées ; descripteurs pour la désignation et le folio.</summary>
public sealed record DiffJsonOptions(bool WithValues = false, EntityDescriber? BeforeState = null, EntityDescriber? AfterState = null);

/// <summary>Sérialisation <c>lammecad-diff/1</c> : UTF-8, fin de ligne « \n », indentation 2, ordre fixe, culture invariante.</summary>
public static class DiffJson
{
    public const string FormatName = "lammecad-diff/1";

    public static string Write(ProjectDiffReport report, DiffSide from, DiffSide to, DiffJsonOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        options ??= new DiffJsonOptions();
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatName);
            Side(w, "from", from);
            Side(w, "to", to);
            w.WriteStartObject("summary");
            w.WriteNumber("added", report.Count(DiffKind.Added));
            w.WriteNumber("removed", report.Count(DiffKind.Removed));
            w.WriteNumber("modified", report.Count(DiffKind.Modified));
            w.WriteStartObject("byType");
            foreach (var g in report.Entries.GroupBy(e => e.EntityType).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                w.WriteStartObject(g.Key);
                w.WriteNumber("added", g.Count(e => e.Kind == DiffKind.Added));
                w.WriteNumber("removed", g.Count(e => e.Kind == DiffKind.Removed));
                w.WriteNumber("modified", g.Count(e => e.Kind == DiffKind.Modified));
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteStartArray("entries");
            foreach (var e in report.Entries)
            {
                var state = e.Kind == DiffKind.Removed ? options.BeforeState : options.AfterState;
                w.WriteStartObject();
                w.WriteString("kind", e.Kind.ToString().ToLowerInvariant());
                w.WriteString("id", e.Id.ToString());
                w.WriteString("type", e.EntityType);
                w.WriteString("designation", state != null && state.Contains(e.Id) ? state.Describe(e.Id) : e.Id.ToString());
                if (state?.FolioNumber(e.Id) is { } n) w.WriteNumber("folio", n); else w.WriteNull("folio");
                w.WriteStartArray("changedProperties");
                foreach (var p in e.ChangedProperties) w.WriteStringValue(p);
                w.WriteEndArray();
                w.WriteBoolean("generated", e.Generated);
                if (options.WithValues)
                {
                    if (e.Before != null) { w.WritePropertyName("before"); w.WriteRawValue(DomainJson.Serialize(e.Before)); }
                    if (e.After != null) { w.WritePropertyName("after"); w.WriteRawValue(DomainJson.Serialize(e.After)); }
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()).Replace("\r\n", "\n");
    }

    private static void Side(Utf8JsonWriter w, string name, DiffSide s)
    {
        w.WriteStartObject(name);
        w.WriteString("kind", s.Kind);
        if (s.Path != null) w.WriteString("path", s.Path);
        if (s.RevisionId is { } id) w.WriteString("revisionId", id.ToString("D"));
        if (s.RevisionName != null) w.WriteString("revisionName", s.RevisionName);
        w.WriteString("contentSha256", s.ContentSha256);
        w.WriteEndObject();
    }
}
