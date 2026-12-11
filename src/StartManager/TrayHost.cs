using Tmds.DBus.Protocol;

namespace StartManager;

// Avalonia's tray icon on Linux is a StatusNotifierItem of the session bus: the tray area shows it only while the
// org.kde.StatusNotifierWatcher service has a registered host (KDE's plasmashell, the GNOME AppIndicator extension, ...).
// Without either, the item is created and never shown: hiding the window would leave the program running with no way back
// from the screen (the risk the plan names for Linux). The probe asks the watcher before the icon is created, so the
// hiding settings simply do not apply and the window says why. Windows has the notification area whenever an icon is made.
//
// The watcher's «IsStatusNotifierHostRegistered» alone is not enough on KDE: the watcher there lives in kded, which answers
// «true» unconditionally (StatusNotifierWatcher::IsStatusNotifierHostRegistered returns true; RegisterStatusNotifierHost is a
// no-op) and does not watch the host's bus name. After plasmashell stops the property therefore stays true while the icon is
// gone (live check of 11.12). A host is a live bus name «org.kde.StatusNotifierHost-<pid>» per the StatusNotifierItem
// specification, so the name is the reliable answer. Other watchers keep their own answer: the GNOME extension is the host
// itself and answers true while it is loaded, and its watcher name leaves the bus when it is not, so there is nothing stale
// to detect there. kded is recognized by the owner process of the watcher name rather than by XDG_CURRENT_DESKTOP: the
// program may be started from a terminal or a service without the desktop variables (they are empty over ssh on the VM).
internal static class TrayHost
{
    private const int TimeoutMs = 1000;
    private const string WatcherName = "org.kde.StatusNotifierWatcher";
    // KDE's host name (the older org.kde prefix of the specification) and the org.freedesktop name of the newer draft.
    private const string HostNamePrefix = "org.kde.StatusNotifierHost-";
    private const string SpecHostNamePrefix = "org.freedesktop.StatusNotifierHost-";

    /// <summary>What the platform can do with the icon now.</summary>
    internal enum TrayHostState
    {
        /// <summary>No watcher or no registered host: an icon would never be shown, so the window must not be hidden.</summary>
        Unavailable,
        /// <summary>The watcher claims a host, but a watcher known to always answer «true» (KDE's kded) has no live host name:
        /// the icon is on no screen now. The icon object may still be created: a returning host shows registered items.</summary>
        Stale,
        /// <summary>A host is registered and nothing proves it is gone: the icon is shown.</summary>
        Available
    }

    /// <summary>The icon is visible only while a StatusNotifier host is live; other platforms need no question.</summary>
    public static bool IsAvailable() => State() == TrayHostState.Available;

    internal static TrayHostState State()
    {
        if (!OperatingSystem.IsLinux()) return TrayHostState.Available;
        try
        {
            // A thread pool thread: the DBus answer must not wait on the UI thread's synchronization context.
            var probe = Task.Run(ProbeAsync);
            if (!probe.Wait(TimeoutMs))
            {
                // The call may still end later; observe its exception so it does not surface as an unobserved task one.
                _ = probe.ContinueWith(static task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
                AppLog.Warning("tray.host.timeout");
                return TrayHostState.Unavailable;
            }
            var state = probe.Result;
            if (state == TrayHostState.Available) AppLog.Info("tray.host.ready");
            else if (state == TrayHostState.Stale) AppLog.Warning("tray.host.stale");
            else AppLog.Warning("tray.host.missing");
            return state;
        }
        catch (Exception exception)
        {
            // No session bus, no watcher service or an unexpected answer: the icon cannot be shown, so hiding is off.
            AppLog.Warning("tray.host.probe.failed", exception);
            return TrayHostState.Unavailable;
        }
    }

    private static async Task<TrayHostState> ProbeAsync()
    {
        var connection = DBusConnection.Session;
        var registered = await ReadHostRegisteredAsync(connection).ConfigureAwait(false);
        // The names are only needed when the watcher promises a host: a false answer ends the question.
        var names = registered ? await connection.ListServicesAsync().ConfigureAwait(false) : [];
        var kded = registered && !HasLiveHostName(names) && await WatcherIsKdedAsync(connection).ConfigureAwait(false);
        return Decide(registered, names, kded);
    }

    /// <summary>The answer of the probe as one decision: the headless tests cover the combinations without a session bus.</summary>
    internal static TrayHostState Decide(bool registered, IReadOnlyCollection<string>? names, bool kdedWatcher) =>
        !registered ? TrayHostState.Unavailable
        : HasLiveHostName(names) ? TrayHostState.Available
        : kdedWatcher ? TrayHostState.Stale
        : TrayHostState.Available;

    /// <summary>A live host is an ordinary bus name; another service whose name merely begins the same way is not a host.</summary>
    internal static bool HasLiveHostName(IEnumerable<string>? names) =>
        names is not null && names.Any(static name =>
            name.StartsWith(HostNamePrefix, StringComparison.Ordinal) ||
            name.StartsWith(SpecHostNamePrefix, StringComparison.Ordinal));

    /// <summary>kded5 was KDE's watcher process in Plasma 5, kded6 in Plasma 6; only those exact names are KDE's watcher.
    /// A lookalike name must not turn hiding off, and a future rename needs a line here: until then its property is trusted,
    /// as it was before this check existed (audit R7-01).</summary>
    internal static bool IsKdedProcess(string? processName) =>
        processName is "kded5" or "kded6";

    private static async Task<bool> ReadHostRegisteredAsync(DBusConnection connection)
    {
        MessageBuffer buffer;
        using (var writer = connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(
                destination: WatcherName,
                path: "/StatusNotifierWatcher",
                @interface: "org.freedesktop.DBus.Properties",
                member: "Get",
                signature: "ss",
                flags: MessageFlags.None);
            writer.WriteString("org.kde.StatusNotifierWatcher");
            writer.WriteString("IsStatusNotifierHostRegistered");
            buffer = writer.CreateMessage();
        }
        return await connection.CallMethodAsync(buffer, ReadHostRegistered, null).ConfigureAwait(false);
    }

    // kded's property is always true, so its owner process decides whether the property can be trusted here. The owner's
    // command name comes from /proc: the process is the user's own and /proc is where the name lives on Linux.
    private static async Task<bool> WatcherIsKdedAsync(DBusConnection connection)
    {
        try
        {
            MessageBuffer buffer;
            using (var writer = connection.GetMessageWriter())
            {
                writer.WriteMethodCallHeader(
                    destination: "org.freedesktop.DBus",
                    path: "/org/freedesktop/DBus",
                    @interface: "org.freedesktop.DBus",
                    member: "GetConnectionUnixProcessID",
                    signature: "s",
                    flags: MessageFlags.None);
                writer.WriteString(WatcherName);
                buffer = writer.CreateMessage();
            }
            var pid = await connection.CallMethodAsync(buffer, ReadProcessId, null).ConfigureAwait(false);
            return IsKdedProcess(ReadProcessName(pid));
        }
        catch (Exception)
        {
            // The owner cannot be read: trust the watcher as before. Turning hiding off for every unknown watcher would break
            // desktops where the icon is fine (the GNOME extension owns no org.kde.StatusNotifierHost name at all).
            AppLog.Debug("tray.host.watcher.unknown");
            return false;
        }
    }

    private static uint ReadProcessId(Message message, object? state) => message.GetBodyReader().ReadUInt32();

    private static string? ReadProcessName(uint pid)
    {
        try { return File.ReadAllText($"/proc/{pid}/comm").Trim(); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool ReadHostRegistered(Message message, object? state) =>
        message.GetBodyReader().ReadVariantValue().GetBool();
}
