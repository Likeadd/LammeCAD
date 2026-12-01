using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>P23 : macros embarquées dans le projet (entité <see cref="ProjectMacro"/>), validation, limites, annulation.</summary>
public class ProjectMacroServiceTests
{
    private static Macro Direct => StarterMacros.Find(StarterMacros.DirectStarter)!;

    [Fact]
    public void Saved_macro_is_listed_loaded_equal_and_undoable_in_one_step()
    {
        var t = new MacroEnv();
        var svc = new ProjectMacroService(t.Doc);
        svc.Save(Direct, overwrite: false).Should().BeNull();
        svc.List().Select(h => h.Name).Should().Equal(StarterMacros.DirectStarter);
        var back = svc.Load(StarterMacros.DirectStarter);
        back.IsOk.Should().BeTrue(back.Error);
        back.Value!.Logic.Should().Be(Direct.Logic);
        back.Value.Fragment.Items.Count.Should().Be(Direct.Fragment.Items.Count);
        t.Doc.UndoName.Should().Contain(StarterMacros.DirectStarter);
        t.Doc.Undo();
        svc.List().Should().BeEmpty();
        t.Doc.Redo();
        svc.Contains(StarterMacros.DirectStarter.ToUpperInvariant()).Should().BeTrue();
    }

    [Fact]
    public void Same_name_needs_overwrite_and_replaces_the_entity()
    {
        var t = new MacroEnv();
        var svc = new ProjectMacroService(t.Doc);
        svc.Save(Direct, false).Should().BeNull();
        svc.Save(Direct, false).Should().NotBeNull();
        var changed = Direct with { Header = Direct.Header with { Description = "autre" } };
        svc.Save(changed, true).Should().BeNull();
        t.Doc.All<ProjectMacro>().Should().HaveCount(1);
        svc.Load(Direct.Header.Name).Value!.Header.Description.Should().Be("autre");
    }

    [Fact]
    public void Delete_is_one_undo_step_and_unknown_is_refused()
    {
        var t = new MacroEnv();
        var svc = new ProjectMacroService(t.Doc);
        svc.Save(Direct, false);
        svc.Delete("inconnue").Should().NotBeNull();
        svc.Delete(Direct.Header.Name).Should().BeNull();
        svc.List().Should().BeEmpty();
        t.Doc.Undo();
        svc.List().Should().HaveCount(1);
    }

    [Fact]
    public void Hostile_entities_are_refused_by_the_document()
    {
        var t = new MacroEnv();
        var good = MacroCodec.Encode(Direct);
        Action add(ProjectMacro m) => () => { using var tx = t.Doc.Begin("x"); tx.Add(m); tx.Commit(); };
        add(new ProjectMacro { Id = EntityId.New(), Name = Direct.Header.Name, Data = new byte[] { 1, 2, 3 } }).Should().Throw<ArgumentException>();
        add(new ProjectMacro { Id = EntityId.New(), Name = "autre nom", Data = good }).Should().Throw<ArgumentException>("le nom doit être celui de l'en-tête");
        add(new ProjectMacro { Id = EntityId.New(), Name = Direct.Header.Name, Data = new byte[ProjectDocument.MaxProjectMacroBytes + 1] }).Should().Throw<ArgumentException>();
        t.Doc.All<ProjectMacro>().Should().BeEmpty();
    }

    [Fact]
    public void Whole_validation_refuses_duplicates_and_too_many_macros()
    {
        var data = MacroCodec.Encode(Direct);
        var one = new ProjectMacro { Id = EntityId.New(), Name = Direct.Header.Name, Data = data };
        var dup = one with { Id = EntityId.New() };
        var info = ProjectDocument.CreateNew("P").Entities.ToList();
        Action dupAct = () => ProjectDocument.ValidateWhole(info.Concat(new[] { one, dup }));
        dupAct.Should().Throw<InvalidDataException>().WithMessage("*déjà embarquée*");
        var many = Enumerable.Range(0, ProjectDocument.MaxProjectMacros + 1).Select(i =>
        {
            var m = Direct with { Header = Direct.Header with { Name = "m" + i } };
            return new ProjectMacro { Id = EntityId.New(), Name = m.Header.Name, Data = MacroCodec.Encode(m) };
        }).ToList();
        Action manyAct = () => ProjectDocument.ValidateWhole(info.Concat(many));
        manyAct.Should().Throw<InvalidDataException>().WithMessage("*trop de macros*");
        ProjectDocument.ValidateWhole(info.Concat(many.Take(ProjectDocument.MaxProjectMacros)));
    }

    [Fact]
    public void Project_macro_inserts_like_a_library_macro()
    {
        var t = new MacroEnv();
        var svc = new ProjectMacroService(t.Doc);
        svc.Save(Direct, false);
        var m = svc.Load(Direct.Header.Name).Value!;
        var r = t.Svc.Insert(m, t.Folio, new Vector2(10, 10), 0, false);
        r.Ok.Should().BeTrue(r.Message);
    }
}
