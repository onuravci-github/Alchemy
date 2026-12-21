using System.Windows;
using Creaps.Updates;

namespace Alchemy;

/// <summary>
/// The "Creaps" row in Settings: open Creaps Hub (or install it), send feedback, buy me a coffee.
/// The Hub install runs on a background thread; its state is kept here so a reopened Settings popup shows it too.
/// </summary>
public static class HubLink
{
    public static bool Installing { get; private set; }
    /// <summary>0..1 while downloading, -1 if the size is unknown.</summary>
    public static double Progress { get; private set; } = -1;
    /// <summary>True after the last install attempt failed (cleared by the next attempt).</summary>
    public static bool Failed { get; private set; }
    /// <summary>Raised on the UI thread whenever the state above changes.</summary>
    public static event Action Changed;

#if LOCAL_TESTS
    /// <summary>Tests only: pretend the Hub is (not) installed, or that the last install failed; show the coffee button.</summary>
    internal static bool? ForceInstalled;
    internal static bool ForceCoffee;
    internal static void ForceFailed(bool f) { Failed = f; }
    public static bool Installed => ForceInstalled ?? CreapsLinks.HubInstalled;
    public static bool CoffeeVisible => ForceCoffee || (CreapsLinks.CoffeeEnabled && !string.IsNullOrEmpty(CreapsLinks.CoffeeUrl));
#else
    public static bool Installed => CreapsLinks.HubInstalled;
    /// <summary>Off until the Buy Me a Coffee account exists (CreapsLinks.CoffeeEnabled).</summary>
    public static bool CoffeeVisible => CreapsLinks.CoffeeEnabled && !string.IsNullOrEmpty(CreapsLinks.CoffeeUrl);
#endif

    /// <summary>Opens the Hub if it is installed, otherwise installs it (and the Hub starts itself).</summary>
    public static void OpenOrInstall()
    {
        if (Installing) return;
        if (Installed && CreapsLinks.OpenHub()) { Ff.Log("Creaps Hub opened"); return; }
        _ = InstallAsync();
    }

    static async Task InstallAsync()
    {
        var ui = Application.Current.Dispatcher;
        Installing = true; Failed = false; Progress = -1;
        Changed?.Invoke();
        Ff.Log("installing Creaps Hub…");
        string err = await Task.Run(() => CreapsLinks.InstallHub("Creaps-Alchemy/" + AppUpdates.Version,
            (got, total) => ui.BeginInvoke(() => { Progress = total > 0 ? (double)got / total : -1; Changed?.Invoke(); }), null));
        Installing = false; Failed = err != null;
        Ff.Log(err == null ? "Creaps Hub installed and started" : "Creaps Hub install failed: " + err);
        Changed?.Invoke();
    }

    public static void SendFeedback()
    {
        string v = AppUpdates.Version;
        bool tr = Loc.Lang == "tr";
        bool ok = CreapsLinks.HasMailApp()
            ? CreapsLinks.OpenUrl(CreapsLinks.FeedbackMailto(AppPaths.Name, v, tr))
            : CreapsLinks.OpenUrl(CreapsLinks.FeedbackGmailUrl(AppPaths.Name, v, tr));
        if (!ok) ok = CreapsLinks.OpenUrl(CreapsLinks.FeedbackGmailUrl(AppPaths.Name, v, tr));
        Ff.Log("feedback mail draft: " + (ok ? "opened" : "could not open"));
    }

    public static void BuyCoffee()
    {
        if (CreapsLinks.CoffeeEnabled && !string.IsNullOrEmpty(CreapsLinks.CoffeeUrl)) CreapsLinks.OpenUrl(CreapsLinks.CoffeeUrl);
    }
}
