using System.Data.Common;

namespace StartManager.Core;

/// <summary>The place and the connection string of the new base window: the string is made from the place until it is edited (the
/// pencil) or pasted whole with parameters the place cannot hold. A file base keeps only its folder: an edited string gives the folder
/// back to the place (<see cref="Apply"/>), as the original's btndtConnectString. The place is the visible target: a later edit of it
/// by the user makes the string from it again, so that a stale edited string never names another base (Codex audit 27.10, P2).</summary>
public sealed class NewBaseConnection(ConnectionKind kind)
{
    private readonly bool onServer = kind == ConnectionKind.Server;
    private string location = "";

    public string Location => location;
    /// <summary>The string as shown: made from the place (values in single quotes, as it goes to 1C) or the edited one.</summary>
    public string Text { get; private set; } = Make(kind == ConnectionKind.Server, "");
    /// <summary>The string is the user's (edited or pasted whole); the place is not sent then.</summary>
    public bool Edited { get; private set; }
    /// <summary>The string field accepts typing: after the pencil or a whole paste.</summary>
    public bool Editable { get; private set; }
    /// <summary>What of the user's file string (applied or pasted) was not taken — only its folder is — until the place or the string
    /// changes again; null when everything was taken. The window keeps it in sight past the next action (Grok audit of step 3b, P2).</summary>
    public string? Notice { get; private set; }

    /// <summary>The place changed by the user. True when an edited string was dropped (the caller says so).</summary>
    public bool SetLocation(string value)
    {
        location = value; Notice = null;
        var dropped = Edited;
        Edited = false; Editable = false;
        Text = Make(onServer, location);
        return dropped;
    }

    /// <summary>The pencil: the string field accepts typing (a server and, as the original, a file base: decision of the user 14.11.2026).</summary>
    public void BeginEdit() => Editable = true;

    /// <summary>The string typed by the user in the open field.</summary>
    public void EditText(string value)
    {
        if (!Editable) return;
        Text = value; Edited = true; Notice = null;
    }

    /// <summary>A file base: the edited string done with (the field left, Enter, any way of the window). Its folder becomes the place and
    /// the string is made from it again, read-only; returns the notice of the parameters not taken (only the folder is, kept in
    /// <see cref="Notice"/>), or null; the field opened and closed without a change returns the notice it had. The window's own string left as it was, or an empty folder while the place is empty, only closes the
    /// field. A string that names no file base (Srvr=, Ref=, ws=, no File=) is refused with <see cref="ArgumentException"/> and stays as
    /// typed, editable. A server base keeps its edited string whole (nothing to do).</summary>
    public string? Apply()
    {
        if (onServer) return null;
        // Opened and closed without a change: the notice of the string applied before stays (Codex recheck 2 of step 3b, P3).
        if (!Edited) { Editable = false; return Notice; }
        var (folder, notice) = FileTarget();
        SetLocation(folder);
        Notice = notice;
        return notice;
    }

    /// <summary>«Вставить»: the place, and the whole string when it has other parameters.</summary>
    public void Paste(PastedConnection pasted)
    {
        SetLocation(pasted.Location);
        Notice = onServer ? null : pasted.Notice;
        if (!onServer || pasted.ConnectionString.Length == 0) return;
        Text = pasted.ConnectionString; Edited = true; Editable = true;
    }

    /// <summary>The place and the string of <see cref="NewBaseRequest"/>: one of them, never both stale.
    /// A file base's edited string not applied yet gives its folder (or <see cref="ArgumentException"/>, as <see cref="Apply"/>).</summary>
    public (string Location, string ConnectionString) ForRequest() =>
        !Edited ? (location.Trim(), "") : onServer ? ("", Text.Trim()) : (FileTarget().Folder.Trim(), "");

    // The folder of the edited file string: the place itself while the string is still the window's own (or names no folder and there is
    // none yet), otherwise the folder the string names (Grok audit of step 3b, P3: «File='';» could not be closed).
    private (string Folder, string? Notice) FileTarget()
    {
        if (Text.Trim() == Make(false, location)) return (location, null);
        var (folder, notice) = FileFolder(Text, allowEmpty: location.Trim().Length == 0);
        return (folder.Length == 0 ? location : folder, notice);
    }

    /// <summary>The folder of a file base's connection string typed by the user; other parameters are not taken (a notice says so).
    /// A line of the list («Connect=File=…») is taken as the «Вставить» button takes it.</summary>
    private static (string Folder, string? Notice) FileFolder(string text, bool allowEmpty)
    {
        var value = text.Trim();
        if (value.StartsWith("Connect=", StringComparison.OrdinalIgnoreCase)) value = value["Connect=".Length..].Trim();
        if (value.Any(char.IsControl)) throw new ArgumentException("Строка соединения не должна содержать переносы строк.");
        DbConnectionStringBuilder parts;
        try { parts = new DbConnectionStringBuilder { ConnectionString = value }; }
        catch (ArgumentException) { throw new ArgumentException("Строка соединения записана неверно: ожидается File='каталог базы';."); }
        // The next step named for each kind: the places of the «Добавить» panel (NewBasePlacement).
        if (parts.ContainsKey("ws"))
            throw new ArgumentException("Строка соединения указывает на базу на веб-сервере (ws): здесь создаётся база на компьютере, нужен только File='каталог базы';. Базу на веб-сервере подключите командой «Добавить» → «Web-сервер».");
        if (parts.ContainsKey("Srvr") || parts.ContainsKey("Ref"))
            throw new ArgumentException("Строка соединения указывает не на файловую базу (Srvr, Ref): здесь создаётся база на компьютере, нужен только File='каталог базы';. Базу на сервере создайте командой «Добавить» → «Сервер».");
        var folder = parts.TryGetValue("File", out var found) ? found?.ToString()?.Trim() ?? "" : "";
        if (folder.Length == 0 && allowEmpty && (parts.Count == 0 || parts.Count == 1 && parts.ContainsKey("File"))) return ("", null);
        if (folder.Length == 0) throw new ArgumentException("В строке соединения нет каталога базы: нужен File='каталог базы';.");
        return (folder, parts.Count > 1 ? BaseClipboard.IgnoredFileParameters : null);
    }

    /// <summary>The place of a connected existing base: an edited server string is what the user means — its server and name, as for a
    /// creation (<see cref="ArgumentException"/> when it names none). Not checked further here.</summary>
    public string ConnectTarget()
    {
        var (place, connection) = ForRequest();
        return connection.Length == 0 ? place
            : InfobaseCreation.ToEntry(new NewBaseRequest { Client = "x", Kind = ConnectionKind.Server, ConnectionString = connection }, "x", "", "").Location;
    }

    private static string Make(bool onServer, string location)
    {
        static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
        var text = location.Trim();
        if (!onServer) return $"File={Quote(text)};";
        return text.IndexOf('\\') is var split and > 0 ? $"Srvr={Quote(text[..split])};Ref={Quote(text[(split + 1)..])};" : $"Srvr={Quote(text)};Ref='';";
    }
}
