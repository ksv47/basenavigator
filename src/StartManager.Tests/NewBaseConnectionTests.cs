using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// The place and the string of the new base window (Codex audit 27.10, P2): the request never names a stale base. Synthetic names only.
public sealed class NewBaseConnectionTests
{
    private const string Full = "Srvr='demo-server';Ref='Nordwind';DBMS='PostgreSQL';DBSrvr='db-test';DB='nordwind';";

    private static string Target(NewBaseConnection state)
    {
        var (location, connection) = state.ForRequest();
        return InfobaseCreation.ToEntry(new NewBaseRequest { Client = "x", Kind = ConnectionKind.Server, Location = location, ConnectionString = connection }, "x", "", "").Location;
    }

    [Fact] public void StringIsMadeFromThePlace()
    {
        var state = new NewBaseConnection(ConnectionKind.Server);
        Assert.Equal("Srvr='';Ref='';", state.Text);
        Assert.False(state.SetLocation(@"demo-server\Nord'wind"));
        Assert.Equal("Srvr='demo-server';Ref='Nord''wind';", state.Text);
        Assert.False(state.Edited); Assert.False(state.Editable);
        Assert.Equal((@"demo-server\Nord'wind", ""), state.ForRequest());
        var file = new NewBaseConnection(ConnectionKind.File);
        file.SetLocation(@"D:\Bases\Demo"); file.EditText("x");
        Assert.Equal(@"File='D:\Bases\Demo';", file.Text);
        Assert.False(file.Editable); Assert.False(file.Edited); Assert.Equal((@"D:\Bases\Demo", ""), file.ForRequest());
    }

    // The pencil of a file base (decision of the user 14.11.2026, as the original): the edited string gives its folder back to the place.
    [Fact] public void FileStringEditedGivesItsFolderToThePlace()
    {
        var file = new NewBaseConnection(ConnectionKind.File);
        file.SetLocation(@"D:\Bases\Demo");
        file.BeginEdit(); Assert.True(file.Editable);
        file.EditText(@"File=""D:\Bases\Nord'wind"";");
        Assert.True(file.Edited);
        // Not applied yet: the request takes the folder of the string, never the stale place.
        Assert.Equal((@"D:\Bases\Nord'wind", ""), file.ForRequest());
        Assert.Equal(@"D:\Bases\Nord'wind", file.ConnectTarget());
        Assert.Null(file.Apply());
        Assert.Equal(@"D:\Bases\Nord'wind", file.Location);
        Assert.Equal(@"File='D:\Bases\Nord''wind';", file.Text);
        Assert.False(file.Edited); Assert.False(file.Editable);
        Assert.Equal((@"D:\Bases\Nord'wind", ""), file.ForRequest());
        Assert.Null(file.Apply());
        // The place typed afterwards makes the string again, as before.
        Assert.False(file.SetLocation(@"D:\Bases\Other"));
        Assert.Equal(@"File='D:\Bases\Other';", file.Text);
    }

    [Fact] public void FileStringKeepsOnlyTheFolderAndSaysSo()
    {
        var file = new NewBaseConnection(ConnectionKind.File);
        file.BeginEdit(); file.EditText(@"File='D:\Bases\Demo';Usr='u';Pwd='p';");
        Assert.Equal(BaseClipboard.IgnoredFileParameters, file.Apply());
        Assert.Equal(@"File='D:\Bases\Demo';", file.Text);
        Assert.DoesNotContain("Pwd", file.Text);
    }

    [Theory]
    [InlineData("Srvr='demo-server';Ref='Nordwind';", "не на файловую")] [InlineData(@"File='D:\x';Srvr='s';", "не на файловую")]
    [InlineData("ws='https://srv/demo';", "«Web-сервер»")] [InlineData("Usr='u';", "нет каталога")] [InlineData("File='';", "нет каталога")]
    [InlineData("File='D:\\x", "записана неверно")] [InlineData("File='D:\\x';\nUsr='u';", "переносы")]
    public void FileStringWithoutAFolderIsRefusedAndStaysEditable(string text, string reason)
    {
        var file = new NewBaseConnection(ConnectionKind.File);
        file.SetLocation(@"D:\Bases\Demo");
        file.BeginEdit(); file.EditText(text);
        Assert.Contains(reason, Assert.Throws<ArgumentException>(() => file.Apply()).Message);
        Assert.Contains(reason, Assert.Throws<ArgumentException>(() => file.ForRequest()).Message);
        Assert.Throws<ArgumentException>(() => file.ConnectTarget());
        // The typed string and the place stay; the field is still open to correct it.
        Assert.Equal(text, file.Text); Assert.Equal(@"D:\Bases\Demo", file.Location);
        Assert.True(file.Edited); Assert.True(file.Editable);
        // The place typed by the user drops the wrong string, as for a server.
        Assert.True(file.SetLocation(@"D:\Bases\Other"));
        Assert.Equal((@"D:\Bases\Other", ""), file.ForRequest());
    }

    // The window's own strings read back (Grok audit of step 3b, P4): a doubled quote, a trailing separator; left unchanged it only closes.
    [Theory]
    [InlineData(@"D:\Bases\a'b")] [InlineData(@"D:\Bases\Demo\")] [InlineData("")] [InlineData(@"\\nas\bases\Демо 'x'")]
    public void TheWindowsOwnStringReadsBack(string place)
    {
        var other = new NewBaseConnection(ConnectionKind.File);
        other.SetLocation(place);
        var own = other.Text;
        // Unchanged: the field closes, nothing refused, even for the empty «File='';» (Grok P3).
        other.BeginEdit(); other.EditText(own);
        Assert.Null(other.Apply());
        Assert.False(other.Editable); Assert.False(other.Edited); Assert.Equal(place, other.Location);
        // Typed into the string of another place: the same folder comes back.
        if (place.Length == 0) return;
        var state = new NewBaseConnection(ConnectionKind.File);
        state.SetLocation(@"D:\Bases\Elsewhere");
        state.BeginEdit(); state.EditText(own);
        Assert.Null(state.Apply());
        Assert.Equal(place, state.Location); Assert.Equal(own, state.Text);
    }

    [Fact] public void PencilWithoutAnEditOnlyCloses()
    {
        var state = new NewBaseConnection(ConnectionKind.File);
        state.BeginEdit();
        Assert.Null(state.Apply());
        Assert.False(state.Editable); Assert.Equal(("", ""), state.ForRequest());
    }

    // An empty folder is only accepted while the place is empty too; other parameters without a folder are refused.
    [Fact] public void AnEmptyFolderClosesOnlyWithAnEmptyPlace()
    {
        var state = new NewBaseConnection(ConnectionKind.File);
        state.BeginEdit(); state.EditText("File=\"\";");
        Assert.Null(state.Apply()); Assert.False(state.Editable);
        state.BeginEdit(); state.EditText("Usr='u';");
        Assert.Contains("нет каталога", Assert.Throws<ArgumentException>(() => state.Apply()).Message);
    }

    // A line of the list as the «Вставить» button takes it (Grok P3).
    [Fact] public void ALineOfTheListIsTakenAsThePasteButtonTakesIt()
    {
        var state = new NewBaseConnection(ConnectionKind.File);
        state.BeginEdit(); state.EditText(@"Connect=File=""D:\Bases\Demo"";");
        Assert.Null(state.Apply());
        Assert.Equal(@"D:\Bases\Demo", state.Location);
        Assert.Equal(BaseClipboard.Paste(@"Connect=File=""D:\Bases\Demo"";", ConnectionKind.File).Location, state.Location);
    }

    // The notice of the parameters not taken stays until the place or the string changes (Grok P2: the window shows it past the next action).
    [Fact] public void TheNoticeStaysUntilThePlaceOrTheStringChanges()
    {
        var state = new NewBaseConnection(ConnectionKind.File);
        state.BeginEdit(); state.EditText(@"File='D:\Bases\Demo';Pwd='p';");
        Assert.Null(state.Notice);
        Assert.Equal(BaseClipboard.IgnoredFileParameters, state.Apply());
        Assert.Equal(BaseClipboard.IgnoredFileParameters, state.Notice);
        Assert.Equal((@"D:\Bases\Demo", ""), state.ForRequest());
        Assert.Equal(BaseClipboard.IgnoredFileParameters, state.Notice);
        // The pencil again and closed without a change (Tab, Enter, a way): the notice stays (Codex recheck 2, P3).
        for (var i = 0; i < 2; i++)
        {
            state.BeginEdit();
            Assert.Equal(BaseClipboard.IgnoredFileParameters, state.Apply());
            Assert.False(state.Editable); Assert.Equal(BaseClipboard.IgnoredFileParameters, state.Notice);
            Assert.Equal((@"D:\Bases\Demo", ""), state.ForRequest());
        }
        state.SetLocation(@"D:\Bases\Other");
        Assert.Null(state.Notice);
        state.Paste(BaseClipboard.Paste(@"File=""D:\Bases\X"";Usr=""u"";", ConnectionKind.File));
        Assert.Equal(BaseClipboard.IgnoredFileParameters, state.Notice);
        state.BeginEdit(); state.EditText(@"File='D:\Bases\Y';");
        Assert.Null(state.Notice);
        // A server keeps no such notice: its string goes whole.
        var server = new NewBaseConnection(ConnectionKind.Server);
        server.Paste(BaseClipboard.Paste(Full, ConnectionKind.Server));
        Assert.Null(server.Notice);
    }

    // A server's edited string stays whole: Apply has nothing to do there.
    [Fact] public void ServerStringIsNotApplied()
    {
        var state = new NewBaseConnection(ConnectionKind.Server);
        state.BeginEdit(); state.EditText(Full);
        Assert.Null(state.Apply());
        Assert.True(state.Edited); Assert.Equal(("", Full), state.ForRequest());
    }

    [Fact] public void FullPasteThenPlaceEditTargetsTheNewPlace()
    {
        var state = new NewBaseConnection(ConnectionKind.Server);
        state.Paste(BaseClipboard.Paste(Full, ConnectionKind.Server));
        Assert.True(state.Edited); Assert.True(state.Editable);
        Assert.Equal(Full, state.Text);
        Assert.Equal(@"demo-server\Nordwind", state.Location);
        Assert.Equal(("", Full), state.ForRequest());
        Assert.Equal(@"demo-server\Nordwind", Target(state));
        // The user types another place: the string is made from it again, read-only; the caller is told it was dropped.
        Assert.True(state.SetLocation(@"srv-other\Demo"));
        Assert.False(state.Edited); Assert.False(state.Editable);
        Assert.Equal("Srvr='srv-other';Ref='Demo';", state.Text);
        Assert.Equal((@"srv-other\Demo", ""), state.ForRequest());
        Assert.Equal(@"srv-other\Demo", Target(state));
        Assert.Equal(@"srv-other\Demo", state.ConnectTarget());
        Assert.False(state.SetLocation(@"srv-other\Demo2"));
    }

    [Fact] public void PencilEditThenPlaceEditTargetsTheNewPlace()
    {
        var state = new NewBaseConnection(ConnectionKind.Server);
        state.SetLocation(@"demo-server\Nordwind");
        state.EditText("Srvr='srv-x';Ref='y';");
        Assert.False(state.Edited);   // read-only until the pencil
        state.BeginEdit();
        state.EditText(Full.Replace("Nordwind", "Edited"));
        Assert.True(state.Edited);
        Assert.Equal(@"demo-server\Edited", state.ConnectTarget());
        Assert.Equal(@"demo-server\Edited", Target(state));
        Assert.True(state.SetLocation(@"srv-other\Demo"));
        Assert.Equal(@"srv-other\Demo", Target(state));
        Assert.Equal(@"srv-other\Demo", state.ConnectTarget());
    }

    [Fact] public void SimplePasteAfterFullPasteGivesTheMadeReadOnlyString()
    {
        var state = new NewBaseConnection(ConnectionKind.Server);
        state.Paste(BaseClipboard.Paste(Full, ConnectionKind.Server));
        state.Paste(BaseClipboard.Paste("Srvr=\"srv-other\";Ref=\"Demo\";", ConnectionKind.Server));
        Assert.False(state.Edited); Assert.False(state.Editable);
        Assert.Equal("Srvr='srv-other';Ref='Demo';", state.Text);
        Assert.Equal(@"srv-other\Demo", Target(state));
    }

    [Fact] public void EditedStringWithoutABaseIsRefusedOnConnect()
    {
        var state = new NewBaseConnection(ConnectionKind.Server);
        state.BeginEdit(); state.EditText("DBMS='PostgreSQL';");
        Assert.Throws<ArgumentException>(() => state.ConnectTarget());
    }
}
