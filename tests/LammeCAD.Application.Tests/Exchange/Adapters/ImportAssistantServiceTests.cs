using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests.Exchange.Adapters;

/// <summary>Spec 18 § 8 : enchaînement Select → Probe → Preview → Validate → Create, étapes refusées, document courant intact.</summary>
public class ImportAssistantServiceTests
{
    private sealed class FakeSnapshots : ISourceSnapshotFactory
    {
        public int Taken, Disposed;
        public bool Unchanged = true;
        public string? Fail;

        public Result<SourceSnapshot, string> Take(string path, long maxBytes, CancellationToken cancel)
        {
            Taken++;
            return Fail != null ? Result<SourceSnapshot, string>.Fail(Fail)
                : Result<SourceSnapshot, string>.Ok(new SourceSnapshot(path, "copie", Path.GetFileName(path), 1, "00", () => Disposed++));
        }

        public bool IsUnchanged(SourceSnapshot s) => Unchanged;
    }

    private sealed class FakeAdapter : IProjectAdapter
    {
        public Func<AdapterOptions, Result<AdapterPreview, ConversionReport>> Make = _ => Content(new[] { Item(ItemOutcome.Imported) }, new ProjectInfo { Id = EntityId.New(), Name = "Importé" });
        public string Id => "fake";
        public ValueList<string> Extensions => ValueList.Of(".fake");
        public ProbeResult Probe(string fileName) => fileName.EndsWith(".fake", StringComparison.OrdinalIgnoreCase)
            ? new ProbeResult(ProbeStatus.Supported, "FAKE", null, "k", default) : ProbeResult.Unknown;
        public Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            return Make(options);
        }
    }

    private static ConversionItem Item(ItemOutcome o) => new(o, "x", "x", "");

    private static Result<AdapterPreview, ConversionReport> Content(ConversionItem[] items, params Entity[] content) =>
        Result<AdapterPreview, ConversionReport>.Ok(AdapterPreview.ForNewProject(ConversionReport.Of("fake", "FAKE", "1", items), content.ToValueList()));

    private static Result<AdapterPreview, ConversionReport> AddComponent(AdapterOptions o, bool fail = false) =>
        Result<AdapterPreview, ConversionReport>.Ok(AdapterPreview.ForDocument(ConversionReport.Of("fake", "", "", Array.Empty<ConversionItem>()), o.Target, o.Document, () =>
        {
            using var tx = o.Document.Begin("import");
            tx.Add(new Component { Id = EntityId.New(), Tag = "K1" });
            if (fail) throw new InvalidOperationException("panne");
            tx.Commit();
        }));

    private sealed class Env
    {
        public readonly ProjectDocument Doc = ProjectDocument.CreateNew("courant");
        public readonly FakeSnapshots Snapshots = new();
        public readonly FakeAdapter Adapter = new();
        public readonly ImportAssistantService Svc;
        public AdapterOptions Options(ImportTarget t = ImportTarget.NewProject) => new(t, Doc, new InMemorySymbolCatalog(), Guid.Empty);
        public Env() => Svc = new ImportAssistantService(new IProjectAdapter[] { new SeePrjAdapter(), Adapter }, Snapshots);

        public Env Previewed(ImportTarget t = ImportTarget.NewProject)
        {
            Svc.Select(@"C:\x\a.fake");
            Svc.Probe().Status.Should().Be(ProbeStatus.Supported);
            Svc.Preview(Options(t), default).IsOk.Should().BeTrue();
            return this;
        }
    }

    [Fact]
    public void Nominal_sequence_creates_a_new_project_and_leaves_the_current_document_alone()
    {
        var e = new Env().Previewed();
        int revision = e.Doc.Revision;
        e.Svc.Validate().IsOk.Should().BeTrue();
        var r = e.Svc.Create(default);
        r.IsOk.Should().BeTrue(r.Error);
        r.Value!.Target.Should().Be(ImportTarget.NewProject);
        r.Value.Document.Should().NotBeSameAs(e.Doc);
        r.Value.Document.Info!.Name.Should().Be("Importé");
        e.Doc.Revision.Should().Be(revision);
        e.Snapshots.Disposed.Should().Be(1, "l'instantané est supprimé à la fin");
    }

    [Fact]
    public void Steps_are_refused_when_the_previous_one_is_missing()
    {
        var e = new Env();
        e.Svc.Preview(e.Options(), default).IsOk.Should().BeFalse();
        e.Svc.Validate().IsOk.Should().BeFalse();
        e.Svc.Create(default).IsOk.Should().BeFalse();
        e.Svc.Select(@"C:\x\a.fake");
        e.Svc.Preview(e.Options(), default).IsOk.Should().BeFalse("Probe manque");
        e.Svc.Probe();
        e.Svc.Validate().IsOk.Should().BeFalse("Preview manque");
        e.Svc.Preview(e.Options(), default);
        e.Svc.Create(default).IsOk.Should().BeFalse("Validate manque");
        e.Snapshots.Taken.Should().Be(1);
    }

    [Fact]
    public void Selecting_another_file_or_previewing_again_cancels_the_validation()
    {
        var e = new Env().Previewed();
        e.Svc.Validate();
        e.Svc.Preview(e.Options(), default);
        e.Svc.Create(default).IsOk.Should().BeFalse();
        e.Svc.Validate();
        e.Svc.Select(@"C:\x\b.fake");
        e.Svc.Create(default).IsOk.Should().BeFalse();
        e.Snapshots.Disposed.Should().Be(1);
    }

    [Theory]
    [InlineData("a.seeprj", ProbeStatus.RecognizedOnly)]
    [InlineData("A.SEEPRJ", ProbeStatus.RecognizedOnly)]
    [InlineData("a.sep", ProbeStatus.Unknown)]
    [InlineData("a.zzz", ProbeStatus.Unknown)]
    [InlineData("a.seeprj.", ProbeStatus.Unknown)]
    [InlineData("a.seeprj:b.fake", ProbeStatus.Refused)]
    [InlineData("a", ProbeStatus.Unknown)]
    public void Nothing_is_read_for_recognized_only_refused_or_unknown_files(string name, ProbeStatus status)
    {
        var e = new Env();
        e.Svc.Select(@"C:\x\" + name);
        e.Svc.Probe().Status.Should().Be(status);
        e.Svc.Preview(e.Options(), default).IsOk.Should().BeFalse();
        e.Svc.Validate().IsOk.Should().BeFalse();
        e.Svc.Create(default).IsOk.Should().BeFalse();
        e.Snapshots.Taken.Should().Be(0);
    }

    [Fact]
    public void SeePrj_adapter_recognizes_the_extension_only_proposes_dxf_and_spreadsheet_and_never_previews()
    {
        var a = new SeePrjAdapter();
        a.Extensions.Should().Equal(".seeprj");
        var p = a.Probe("plan.SeePrj");
        p.Status.Should().Be(ProbeStatus.RecognizedOnly);
        p.Alternatives.Should().Equal("dxf", "spreadsheet");
        a.Probe("plan.sep").Status.Should().Be(ProbeStatus.Unknown);
        a.Probe("plan.sep").MessageKey.Should().NotBe(p.MessageKey);
        a.Probe("plan.seeprj.dxf").Status.Should().Be(ProbeStatus.Unknown);
        a.Probe("seeprj").Status.Should().Be(ProbeStatus.Unknown);
        var r = a.Preview(new SourceSnapshot("a", "b", "plan.seeprj", 1, "", () => { }), new Env().Options(), default);
        r.IsOk.Should().BeFalse();
        r.Error!.HasErrors.Should().BeTrue();
        typeof(SeePrjAdapter).GetMethods().Select(m => m.Name).Should().NotContain(n => n.Contains("Export") || n.Contains("Write"));
    }

    [Fact]
    public void A_changed_source_is_refused_before_creation()
    {
        var e = new Env().Previewed();
        e.Svc.Validate();
        e.Snapshots.Unchanged = false;
        e.Svc.Create(default).IsOk.Should().BeFalse();
    }

    [Fact]
    public void Losses_require_an_acknowledgement_and_errors_block_the_validation()
    {
        var e = new Env();
        var info = new ProjectInfo { Id = EntityId.New() };
        e.Adapter.Make = _ => Content(new[] { Item(ItemOutcome.Missing) }, info);
        e.Previewed().Svc.Validate().IsOk.Should().BeTrue();
        e.Svc.Create(default).IsOk.Should().BeFalse("pertes non lues");
        e.Svc.CanCreate.Should().BeFalse();
        e.Svc.Acknowledged = true;
        e.Svc.CanCreate.Should().BeTrue();
        e.Svc.Create(default).IsOk.Should().BeTrue();

        e.Adapter.Make = _ => Content(new[] { Item(ItemOutcome.Error) }, info);
        e.Previewed().Svc.Validate().IsOk.Should().BeFalse();
        e.Svc.Acknowledged.Should().BeFalse("une prise de connaissance ne vaut que pour son aperçu");
    }

    [Fact]
    public void Invalid_content_is_refused_by_the_existing_document_validation()
    {
        var e = new Env();
        var id = EntityId.New();
        e.Adapter.Make = _ => Content(Array.Empty<ConversionItem>(), new Component { Id = id }, new Component { Id = id });
        e.Previewed().Svc.Validate().IsOk.Should().BeFalse();
        e.Svc.Create(default).IsOk.Should().BeFalse();
    }

    [Fact]
    public void Current_document_target_is_one_transaction_and_a_stale_revision_is_refused()
    {
        var e = new Env();
        e.Adapter.Make = o => AddComponent(o);
        e.Previewed(ImportTarget.CurrentDocument).Svc.Validate().IsOk.Should().BeTrue();
        e.Svc.Create(default).Value!.Document.Should().BeSameAs(e.Doc);
        e.Doc.UndoHistory.Should().HaveCount(1);

        e.Previewed(ImportTarget.CurrentDocument).Svc.Validate();
        e.Doc.Undo();
        e.Svc.Create(default).IsOk.Should().BeFalse("document modifié depuis l'aperçu");
        e.Doc.All<Component>().Should().BeEmpty();

        e.Previewed(ImportTarget.NewProject).Svc.Validate();
        var r = e.Svc.Create(default);
        r.Value!.Document.Should().NotBeSameAs(e.Doc);
        r.Value.Document.All<Component>().Should().ContainSingle();
        e.Doc.All<Component>().Should().BeEmpty();
    }

    [Fact]
    public void A_failing_application_or_a_cancellation_changes_nothing()
    {
        var e = new Env();
        e.Adapter.Make = o => AddComponent(o, fail: true);
        e.Previewed(ImportTarget.CurrentDocument).Svc.Validate();
        var before = e.Doc.Entities.ToList();
        e.Svc.Create(default).Error.Should().Contain("panne");
        e.Doc.Entities.Should().Equal(before);
        e.Doc.UndoHistory.Should().BeEmpty();

        var cancelled = new CancellationToken(true);
        e.Previewed(ImportTarget.CurrentDocument).Svc.Validate();
        FluentActions.Invoking(() => e.Svc.Create(cancelled)).Should().Throw<OperationCanceledException>();
        FluentActions.Invoking(() => e.Svc.Preview(e.Options(), cancelled)).Should().Throw<OperationCanceledException>();
        e.Doc.Entities.Should().Equal(before);
        e.Svc.Create(default).IsOk.Should().BeFalse("l'aperçu annulé périme la validation");
    }

    [Fact]
    public void A_refused_snapshot_gives_an_error_report()
    {
        var e = new Env();
        e.Snapshots.Fail = "lien refusé";
        e.Svc.Select(@"C:\x\a.fake");
        e.Svc.Probe();
        var r = e.Svc.Preview(e.Options(), default);
        r.IsOk.Should().BeFalse();
        r.Error!.Items[0].Message.Should().Be("lien refusé");
        e.Svc.Report.Should().BeSameAs(r.Error);
    }
}
