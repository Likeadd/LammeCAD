using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LammeCAD.Domain.Verification;

/// <summary>Entrée analysée (chemin tel que passé en argument, empreinte canonique du contenu, version de schéma du fichier) et résolution des désignations.</summary>
public sealed record VerificationJsonOptions(string? InputPath = null, string? ContentSha256 = null, int? SchemaVersion = null, VerificationContext? Context = null);

/// <summary>Sérialisation <c>lammecad-check/1</c> : UTF-8, fin de ligne « \n », indentation 2, ordre des propriétés fixe, aucune date ni version d'outil.</summary>
public static class VerificationJson
{
    public const string FormatName = "lammecad-check/1";

    public static string Severity(Verification.Severity s) => s.ToString().ToLowerInvariant();

    public static string Write(VerificationReport report, VerificationJsonOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        options ??= new VerificationJsonOptions();
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatName);
            if (options.InputPath != null || options.ContentSha256 != null || options.SchemaVersion != null)
            {
                w.WriteStartObject("input");
                if (options.InputPath != null) w.WriteString("path", options.InputPath);
                if (options.ContentSha256 != null) w.WriteString("contentSha256", options.ContentSha256);
                if (options.SchemaVersion is { } v) w.WriteNumber("schemaVersion", v);
                w.WriteEndObject();
            }
            w.WriteStartObject("summary");
            w.WriteNumber("error", report.Count(Verification.Severity.Error));
            w.WriteNumber("warning", report.Count(Verification.Severity.Warning));
            w.WriteNumber("info", report.Count(Verification.Severity.Info));
            if (report.Worst is { } worst) w.WriteString("worst", Severity(worst)); else w.WriteNull("worst");
            w.WriteEndObject();
            w.WriteStartArray("disclaimers");
            foreach (var d in report.Disclaimers) w.WriteStringValue(d);
            w.WriteEndArray();
            w.WriteStartArray("rules");
            foreach (var r in report.Rules)
            {
                w.WriteStartObject();
                w.WriteString("id", r.Id); w.WriteString("module", r.Module); w.WriteString("severity", Severity(r.DefaultSeverity));
                w.WriteString("origin", r.Origin == RuleOrigin.BuiltIn ? "builtIn" : "plugin");
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("skipped");
            foreach (var s in report.Skipped)
            {
                w.WriteStartObject();
                w.WriteString("id", s.RuleId); w.WriteString("reason", s.Reason);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("findings");
            foreach (var f in report.Findings)
            {
                w.WriteStartObject();
                w.WriteString("rule", f.RuleId);
                w.WriteString("severity", Severity(f.Severity));
                w.WriteString("module", f.Module);
                if (f.Subject is { } sub)
                {
                    w.WriteString("subject", sub.ToString());
                    w.WriteString("subjectText", options.Context?.Describe(sub) ?? "");
                }
                else { w.WriteNull("subject"); w.WriteString("subjectText", ""); }
                w.WriteStartArray("related");
                foreach (var r in f.Related) w.WriteStringValue(r.ToString());
                w.WriteEndArray();
                if (f.FolioId is { } fid && options.Context?.FolioNumber(fid) is { } num) w.WriteNumber("folio", num); else w.WriteNull("folio");
                w.WriteString("message", f.Message);
                w.WriteString("detail", f.Detail);
                w.WriteString("fingerprint", f.Fingerprint);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()).Replace("\r\n", "\n");
    }
}
