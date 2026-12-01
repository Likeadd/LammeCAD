using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.UI.ViewModels;

/// <summary>Anomalie de repérage ou de renvois croisés du panneau Résultats ; <see cref="Target"/> = symbole où naviguer.</summary>
public sealed record TagIssueRow(TagIssueKind Kind, string KindText, string Subject, string FolioText, string Detail, EntityId? Target)
{
    public static string KindLabel(TagIssueKind k) => k switch
    {
        TagIssueKind.DuplicateTag => Text.Get("taggingvms.018"),
        TagIssueKind.MultipleCoils => Text.Get("taggingvms.017"),
        TagIssueKind.OrphanContact => Text.Get("taggingvms.016"),
        TagIssueKind.MissingComponent => Text.Get("taggingvms.015"),
        TagIssueKind.ContactOverCapacity => Text.Get("taggingvms.014"),
        TagIssueKind.InvalidContactCapacity => Text.Get("taggingvms.013"),
        TagIssueKind.WireNumberConflict => Text.Get("issuerow.006"),
        TagIssueKind.WireNumberDuplicate => Text.Get("issuerow.005"),
        TagIssueKind.MissingFolio => Text.Get("taggingvms.012"),
        TagIssueKind.DuplicateFolioNumber => Text.Get("taggingvms.011"),
        _ => k.ToString(),
    };

    public static TagIssueRow From(TagIssue i, DeviceModel devices, ProjectDocument doc)
    {
        var dev = devices.Devices.FirstOrDefault(d => d.Id == i.Subject) ?? devices.DeviceOf(i.Subject);
        EntityId? target = doc.Get(i.Subject) is FolioEntity ? i.Subject : dev?.Anchor.Symbol.Id;
        var folio = target is { } t && doc.Get<FolioEntity>(t) is { } fe ? doc.Get<Folio>(fe.FolioId) : null;
        var subjectFolio = doc.Get<Folio>(i.Subject);
        string subject = subjectFolio != null ? Text.Format("taggingvms.010", subjectFolio.Number, subjectFolio.Name)
            : dev == null ? i.Subject.ToString() : dev.Tag.Length > 0 ? dev.Tag : dev.Anchor.Symbol.SymbolKey;
        return new TagIssueRow(i.Kind, KindLabel(i.Kind), subject, folio == null ? "—" : $"{folio.Number} - {folio.Name}", i.Detail, target);
    }
}

/// <summary>Ligne du tableau « Raccordement » (liste de bornier, de câble ou de composant) ; <c>Item</c> = borne, âme ou symbole d'origine.</summary>
public sealed record ConnectionTableRow(string Kind, string List, int Level, string Side, string From, string To, string Wire, string Potential, string Cable, string Core, string Color, string Section, EntityId Item)
{
    public static ConnectionTableRow Of(string kind, string list, ConnectionRow r) =>
        new(kind, list, r.Level, r.Side, r.From, r.To, r.WireNumber, r.Potential, r.Cable, r.Core, r.Color,
            r.Section > 0 ? r.Section.ToString("0.###", CultureInfo.GetCultureInfo("fr-FR")) : "", r.Item);
}
