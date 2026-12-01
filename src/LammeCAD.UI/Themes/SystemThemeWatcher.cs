using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LammeCAD.UI;

/// <summary>
/// Écoute des changements de thème de Windows (H6, spec 17 § 7) : <see cref="SystemEvents.UserPreferenceChanged"/> (thème clair/sombre des applications)
/// et <see cref="SystemParameters.StaticPropertyChanged"/> (contraste élevé). Actif seulement quand le mode choisi est « système » ;
/// <see cref="Dispose"/> désabonne (fermeture de la fenêtre, changement de mode). Le rappel est toujours exécuté sur le thread de l'interface.
/// </summary>
public sealed class SystemThemeWatcher : IDisposable
{
    private static int _subscribers;
    private readonly Dispatcher _dispatcher;
    private readonly Action _onChange;
    private bool _disposed;

    /// <summary>Nombre d'abonnements actifs aux événements Windows (tests de fuite d'abonnés).</summary>
    public static int SubscriberCount => Volatile.Read(ref _subscribers);

    public SystemThemeWatcher(Dispatcher dispatcher, Action onChange)
    {
        _dispatcher = dispatcher;
        _onChange = onChange;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemParameters.StaticPropertyChanged += OnStaticPropertyChanged;
        Interlocked.Increment(ref _subscribers);
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility) Notify();
    }

    private void OnStaticPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.HighContrast) or null or "") Notify();
    }

    /// <summary>Signale un changement (appelé par les événements Windows ; injectable par les tests).</summary>
    public void Notify()
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(() => { if (!_disposed) _onChange(); });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemParameters.StaticPropertyChanged -= OnStaticPropertyChanged;
        Interlocked.Decrement(ref _subscribers);
    }
}
