using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI;

/// <summary>Réponse à la proposition de mise à jour.</summary>
public enum UpdateChoice { Install, Later, Skip }

/// <summary>Ce que la fenêtre de mise à jour présente : versions, taille, nature de l'installation, notes de version.</summary>
public sealed record UpdateOffer(string Current, string Latest, string KindText, double SizeMb, string Notes, bool CanSkip);

/// <summary>Notes de version GitHub (markdown) réduites à des lignes lisibles, et lien « tous les changements ».</summary>
internal static class UpdateNotes
{
    private static readonly Regex ChangelogUrl = new(@"https?://\S+", RegexOptions.Compiled);

    internal static (IReadOnlyList<string> Lines, string? ChangelogUrl) Clean(string? notes)
    {
        var lines = new List<string>();
        string? url = null;
        foreach (var raw in (notes ?? "").Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.Contains("Full Changelog", StringComparison.OrdinalIgnoreCase))
            {
                url = ChangelogUrl.Match(line) is { Success: true } m ? m.Value.TrimEnd('.', ')') : url;
                continue;
            }
            line = Regex.Replace(line, @"^#+\s*", "");
            line = Regex.Replace(line, @"^[*\-+]\s+", "• ");
            line = Regex.Replace(line, @"\[([^\]]+)\]\([^)]*\)", "$1");
            line = line.Replace("**", "").Replace("__", "").Replace("`", "");
            if (line.Length > 0) lines.Add(line);
        }
        return (lines, url);
    }
}

/// <summary>
/// « Mise à jour de LammeCAD » : bandeau de version (actuelle → nouvelle), taille et nature du téléchargement, nouveautés défilantes,
/// puis Installer maintenant / Plus tard / Ignorer cette version. Couleurs = jetons <c>Volt.*</c>.
/// </summary>
public sealed class UpdateWindow : Window
{
    internal UpdateChoice Choice { get; private set; } = UpdateChoice.Later;
    internal Button InstallButton { get; } = new() { IsDefault = true, MinWidth = 170, Padding = new Thickness(18, 8, 18, 8) };
    internal Button LaterButton { get; } = new() { IsCancel = true, MinWidth = 110, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, 10, 0) };
    internal Button? SkipButton { get; }

    public UpdateWindow(UpdateOffer offer)
    {
        Resources.MergedDictionaries.Add(Visuals.Styles());
        Title = Text.Get("update.title");
        Width = 540; SizeToContent = SizeToContent.Height; MaxHeight = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        AutomationProperties.SetName(this, Title);
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");

        var badge = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        badge.SetResourceReference(Border.BackgroundProperty, "Volt.Accent");
        var arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M8,2.5 V10.5 M4.5,7 L8,10.5 L11.5,7 M3.5,13.5 H12.5"), Width = 22, Height = 22, Stretch = Stretch.Uniform,
            StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Volt.OnAccent");
        badge.Child = arrow;

        var headline = Visuals.Title(Text.Get("update.window.headline"), 20);
        var versions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        versions.Children.Add(Pill("v" + offer.Current, accent: false));
        var to = Visuals.Muted("→");
        to.Margin = new Thickness(10, 0, 10, 0);
        to.VerticalAlignment = VerticalAlignment.Center;
        versions.Children.Add(to);
        versions.Children.Add(Pill("v" + offer.Latest, accent: true));
        var header = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        header.Children.Add(badge);
        header.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { headline, versions } });

        var facts = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        facts.Children.Add(Fact(Text.Format("update.window.size", offer.SizeMb.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture), offer.KindText)));
        facts.Children.Add(Fact(Text.Get("update.window.restart")));

        var content = new StackPanel { Margin = new Thickness(28, 24, 28, 22), Children = { header, facts } };

        var (lines, changelog) = UpdateNotes.Clean(offer.Notes);
        if (lines.Count > 0)
        {
            var label = new TextBlock { Text = Text.Get("update.window.notes"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 6) };
            var list = new StackPanel();
            foreach (var l in lines) list.Children.Add(new TextBlock { Text = l, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            var scroll = new ScrollViewer { MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Padding = new Thickness(0, 0, 6, 0) };
            var frame = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(14, 12, 8, 8), Child = scroll };
            frame.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
            frame.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
            content.Children.Add(label);
            content.Children.Add(frame);
        }
        if (changelog != null && Uri.TryCreate(changelog, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            var link = new Hyperlink(new Run(Text.Get("update.window.changelog"))) { NavigateUri = uri };
            link.SetResourceReference(TextElement.ForegroundProperty, "Volt.Accent");
            link.RequestNavigate += (_, e) =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { }
                e.Handled = true;
            };
            content.Children.Add(new TextBlock(link) { Margin = new Thickness(0, 10, 0, 0) });
        }

        InstallButton.Content = Text.Get("update.btn.install");
        AutomationProperties.SetName(InstallButton, InstallButton.Content.ToString()!);
        InstallButton.Click += (_, _) => Close(UpdateChoice.Install);
        LaterButton.Content = Text.Get("update.btn.later");
        AutomationProperties.SetName(LaterButton, LaterButton.Content.ToString()!);
        LaterButton.Click += (_, _) => Close(UpdateChoice.Later);

        var buttons = new DockPanel { Margin = new Thickness(0, 22, 0, 0), LastChildFill = false };
        if (offer.CanSkip)
        {
            SkipButton = new Button { Content = Text.Get("update.btn.skip"), Padding = new Thickness(10, 8, 10, 8), Style = (Style)Resources["Modern.Flat"] };
            SkipButton.SetResourceReference(Control.ForegroundProperty, "Volt.TextMuted");
            AutomationProperties.SetName(SkipButton, Text.Get("update.btn.skip"));
            SkipButton.Click += (_, _) => Close(UpdateChoice.Skip);
            DockPanel.SetDock(SkipButton, Dock.Left);
            buttons.Children.Add(SkipButton);
        }
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { LaterButton, InstallButton } };
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        content.Children.Add(buttons);
        Content = content;
    }

    /// <summary>Enregistre le choix puis ferme (ou le mémorise hors affichage modal : tests).</summary>
    internal void Close(UpdateChoice choice)
    {
        Choice = choice;
        if (IsVisible) DialogResult = choice == UpdateChoice.Install;
    }

    private static Border Pill(string text, bool accent)
    {
        var label = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var pill = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 3, 12, 4), BorderThickness = new Thickness(1), Child = label };
        pill.SetResourceReference(Border.BorderBrushProperty, accent ? "Volt.Accent" : "Volt.Border");
        pill.SetResourceReference(Border.BackgroundProperty, accent ? "Volt.Accent" : "Volt.Surface");
        label.SetResourceReference(TextBlock.ForegroundProperty, accent ? "Volt.OnAccent" : "Volt.Text");
        return pill;
    }

    private static UIElement Fact(string text)
    {
        var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 7, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        dot.SetResourceReference(Border.BackgroundProperty, "Volt.Accent");
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(dot, Dock.Left);
        row.Children.Add(dot);
        row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        return row;
    }
}
