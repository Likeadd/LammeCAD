using System.Windows;
using System.Windows.Threading;

namespace LammeCAD.UI.Tests;

/// <summary>
/// Un seul thread STA de longue durée possède l'<see cref="System.Windows.Application"/> du processus de test (comme l'interface réelle) :
/// les ressources d'application (jetons <c>Volt.*</c>) ne sont accessibles que depuis ce thread. Toutes les classes de test y délèguent leur travail WPF.
/// </summary>
internal static class StaHost
{
    private static readonly Lazy<Dispatcher> Host = new(Start);

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            lock (ThemeTests.PackLock)
                if (System.Windows.Application.Current == null) _ = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "LammeCAD.UI.Tests STA" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }

    public static T Run<T>(Func<T> f)
    {
        T? result = default; Exception? error = null;
        Host.Value.Invoke(() =>
        {
            try { result = f(); }
            catch (Exception ex) { error = ex; }
        });
        if (error != null) throw new InvalidOperationException(error.ToString(), error);
        return result!;
    }
}
