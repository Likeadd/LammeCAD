using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI;

/// <summary>
/// Écran de démarrage : logo, nom et devise, affiché pendant la construction de la fenêtre principale puis fermé dès son premier rendu. Couleurs = jetons <c>Volt.*</c>.
/// </summary>
public sealed class SplashWindow : Window
{
    public SplashWindow()
    {
        Title = "LammeCAD";
        Width = 460; Height = 300;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        Topmost = false;
        AutomationProperties.SetName(this, Title);
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");

        var name = new TextBlock { Text = "LammeCAD", FontSize = 30, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 6) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Volt.Accent");
        var tagline = new TextBlock { Text = Text.Get("splash.tagline"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
        tagline.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var version = typeof(SplashWindow).Assembly.GetName().Version;
        var loading = new TextBlock { Text = $"{Text.Get("splash.loading")}  ·  {version?.Major}.{version?.Minor}.{version?.Build}", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 0) };
        loading.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var logo = StartWindow.Logo(72);
        logo.HorizontalAlignment = HorizontalAlignment.Center;

        var card = new Border
        {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Margin = new Thickness(10), Padding = new Thickness(24),
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { logo, name, tagline, loading } },
        };
        card.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        Content = card;
    }

    /// <summary>Ferme l'écran une fois <paramref name="main"/> chargée et dessinée, avant l'écran d'accueil (lancé au repos de l'application).</summary>
    internal void CloseWhenRendered(Window main)
    {
        void Done(object? sender, RoutedEventArgs e)
        {
            main.Loaded -= Done;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, Close);
        }
        main.Loaded += Done;
    }
}
