using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Appearance;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Captures de quelques fenêtres (thème sombre), jointes au run quand <c>LAMMECAD_SHOTS</c> donne un dossier.</summary>
[Collection("MainWindow")]
public class WindowCaptureTests
{
    [Theory]
    [InlineData("form")]
    [InlineData("folios")]
    [InlineData("start")]
    [InlineData("explorer")]
    public void Shot(string name)
    {
        using var rig = new Rig();
        ThemeHotSwitchTests.OnSta(() =>
        {
            using var _ = Text.Use(Text.French);
            var ui = new FakeUi();
            var vm = rig.Vm(ui);
            vm.PreviewAppearance(vm.Appearance with { Interface = vm.Appearance.Interface with { Mode = ThemeMode.Dark } });
            ChromeResources.Apply(vm.Tokens);
            for (int i = 0; i < 2; i++) vm.Registry.Execute("folio.add");
            using (var tx = vm.Doc.Begin("captures"))
            {
                int[] counts = { 30, 8, 124 };
                int f = 0;
                foreach (var folio in vm.Doc.All<Folio>().ToList())
                    for (int i = 0; i < counts[f % 3]; i++)
                    {
                        tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = "iec.contact.no", Position = new Point2(20 + i % 20 * 10, 20 + i / 20 * 10) });
                        if (i == counts[f % 3] - 1) { f++; break; }
                    }
                tx.Commit();
            }
            Window win;
            FrameworkElement? part = null;
            if (name == "form")
            {
                IReadOnlyList<FormField>? fields = null;
                ui.FormEdit = x => fields = x.ToList();
                vm.Registry.Execute("edit.find.replace");
                ui.FormEdit = null;
                win = new FormWindow(Text.Get("cmd.edit.find.replace"), fields!, () => Text.Get("p12.find.empty"));
            }
            else if (name == "folios") win = new FolioExplorerWindow(vm) { Width = 620, Height = 420 };
            else if (name == "start") { vm.Settings.RecentProjects.Clear(); win = new StartWindow(vm); typeof(StartWindow).GetMethod("Show", BindingFlags.NonPublic | BindingFlags.Instance, new[] { typeof(string) })!.Invoke(win, new object[] { "projects" }); }
            else { var m = ThemeHotSwitchTests.Show(vm); m.ExplorerFilterBox.Text = "zzzz"; ThemeHotSwitchTests.Flush(); win = m; part = m.Explorer; }
            win.ShowInTaskbar = false; win.ShowActivated = false; win.WindowStartupLocation = WindowStartupLocation.Manual; win.Left = 0; win.Top = 0;
            if (!win.IsVisible) win.Show();
            ThemeHotSwitchTests.Flush();
            if (win is FormWindow) typeof(FormWindow).GetMethod("Accept", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(win, null);
            win.UpdateLayout();
            ThemeHotSwitchTests.Flush();
            var root = part ?? (FrameworkElement)VisualTreeHelper.GetChild(win, 0);
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * 1.5), (int)Math.Ceiling(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            bmp.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            var dir = Environment.GetEnvironmentVariable("LAMMECAD_SHOTS");
            enc.Frames[0].PixelWidth.Should().BeGreaterThan(100, name);
            if (dir is { Length: > 0 })
            {
                Directory.CreateDirectory(dir);
                using var s = File.Create(Path.Combine(dir, "fenetre-" + name + ".png"));
                enc.Save(s);
            }
            win.Close();
            return 0;
        });
    }
}
