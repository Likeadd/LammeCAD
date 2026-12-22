using System.IO;
using System.Windows;
using System.Windows.Threading;
using FluentAssertions;
using LammeCAD.Domain.Exchange;
using LammeCAD.Infrastructure.Import;
using LammeCAD.UI.Panels;
using Xunit;
using Xunit.Abstractions;

namespace LammeCAD.UI.Tests;

/// <summary>ADR-0024 : couche de la carte graphique et processus de lecture DWG, dans le vrai environnement Windows.</summary>
[Collection("MainWindow")]
public class GpuCanvasTests(ITestOutputHelper output)
{
    /// <summary>Avec une carte utilisable la couche dessine ; sans elle, la vue revient au dessin habituel et le réglage se coupe avec un motif au journal.</summary>
    [Fact]
    public void Turning_the_setting_on_draws_with_the_card_or_falls_back_with_a_reason()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.GpuCanvas.Should().BeFalse("le réglage est un essai, désactivé par défaut");
        StaHost.Run(() =>
        {
            var host = new FolioHost { DataContext = vm.ActiveFolio };
            var win = new Window { Content = host, Width = 640, Height = 480, ShowInTaskbar = false, ShowActivated = false };
            try
            {
                win.Show();
                Idle();
                host.Canvas.GpuLayer.Should().BeNull();
                vm.GpuCanvas = true;
                for (int i = 0; i < 5; i++) { vm.ActiveFolio!.Selection.Set(Array.Empty<LammeCAD.Domain.Entities.EntityId>()); Idle(); }
                output.WriteLine("carte graphique : " + (vm.GpuCanvas ? "utilisée" : "refusée"));
                if (vm.GpuCanvas) host.Canvas.GpuLayer.Should().NotBeNull();
                else host.Canvas.GpuLayer.Should().BeNull();
                vm.GpuCanvas = false;
                Idle();
                host.Canvas.GpuLayer.Should().BeNull();
                host.Layers.Children.OfType<GpuCanvasLayer>().Should().BeEmpty();
            }
            finally { win.Close(); }
            return true;
        });
    }

    /// <summary>L'application relancée avec <c>--convert-dwg</c> convertit et se ferme sans fenêtre ; un fichier abîmé est refusé.</summary>
    [Fact]
    public void The_application_reads_a_dwg_in_its_own_process()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "LammeCAD.exe");
        File.Exists(exe).Should().BeTrue("l'application est copiée à côté des tests");
        var dwg = DwgConverter.FromDxf(System.Text.Encoding.ASCII.GetBytes("0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\n1\n20\n2\n11\n30\n21\n40\n0\nENDSEC\n0\nEOF\n"));
        var before = DwgConverter.HostExecutable;
        DwgConverter.HostExecutable = exe;
        try
        {
            System.Text.Encoding.ASCII.GetString(DwgConverter.ToDxf(dwg)).Should().Contain("LINE");
            FluentActions.Invoking(() => DwgConverter.ToDxf("AC1032"u8.ToArray())).Should().Throw<ImportException>();
        }
        finally { DwgConverter.HostExecutable = before; }
    }

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
}
