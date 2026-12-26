using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// The page «Аутентификация»: the enterprise login and password fill the configurator's ones while those were not edited by
// hand, and switch its checkbox on unless the user changed that by hand. Saved settings and the vault format stay the same.
public sealed class AuthenticationSyncUiTests
{
    private const string EnterpriseUser = "Пользователь 1С:Предприятия";
    private const string EnterprisePassword = "Пароль 1С:Предприятия";
    private const string DesignerUser = "Пользователь конфигуратора";
    private const string DesignerPassword = "Пароль конфигуратора";
    private const string EnterpriseLogin = "Параметры аутентификации для режима «1С:Предприятие»";
    private const string DesignerLogin = "Параметры аутентификации для режима «Конфигуратор»";

    private sealed class Session
    {
        public BaseEntry? Entry;
        public IReadOnlyDictionary<PasswordRole, string?>? Passwords;
        public int Saves;
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(x => AutomationProperties.GetName(x) == name);

    private static Button ButtonNamed(Window window, string name) =>
        window.GetVisualDescendants().OfType<Button>().Single(x => x.Content?.ToString() == name || AutomationProperties.GetName(x) == name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static (BaseDialog Dialog, Session Session) Open(BaseEntry? entry, IReadOnlyDictionary<PasswordRole, string>? saved = null)
    {
        var session = new Session();
        var dialog = new BaseDialog(entry, [], "", saved ?? new Dictionary<PasswordRole, string>(), null,
            (result, passwords, _) => { session.Entry = result; session.Passwords = passwords; session.Saves++; return Task.FromResult<string?>(null); },
            (_, _, _, _) => Task.FromResult(true), startPage: 2);
        dialog.Show();
        Headless.Pump(() => dialog.IsVisible && dialog.Bounds.Width > 0);
        return (dialog, session);
    }

    private static BaseEntry Demo(string name = "Demo") => new()
    {
        Id = Guid.NewGuid(), Name = name, Kind = ConnectionKind.File, Location = Path.Combine(Path.GetTempPath(), "bn-auth-demo")
    };

    [AvaloniaFact]
    public void EnterpriseUserAndPasswordFillDesignerAndTurnItsCheckboxOn()
    {
        var (dialog, session) = Open(Demo());
        try
        {
            var enterpriseLogin = Named<CheckBox>(dialog, EnterpriseLogin);
            var designerLogin = Named<CheckBox>(dialog, DesignerLogin);
            var enterpriseUser = Named<TextBox>(dialog, EnterpriseUser);
            var enterprisePassword = Named<TextBox>(dialog, EnterprisePassword);
            var designerUser = Named<TextBox>(dialog, DesignerUser);
            var designerPassword = Named<TextBox>(dialog, DesignerPassword);

            Assert.False(designerLogin.IsChecked == true);
            enterpriseLogin.IsChecked = true;
            enterpriseUser.Text = "Admin";
            Headless.Pump(() => designerUser.Text == "Admin");
            Assert.Equal("Admin", designerUser.Text);
            Assert.True(designerLogin.IsChecked == true);

            // The auto-filled value follows further input in the enterprise field.
            enterpriseUser.Text = "OtherAdmin";
            Headless.Pump(() => designerUser.Text == "OtherAdmin");
            Assert.Equal("OtherAdmin", designerUser.Text);

            enterprisePassword.Text = "s3cret";
            Headless.Pump(() => designerPassword.Text == "s3cret");
            Assert.Equal("s3cret", designerPassword.Text);

            Click(ButtonNamed(dialog, "Сохранить"));
            Headless.Pump(() => session.Saves == 1 && !dialog.IsVisible);

            Assert.NotNull(session.Entry);
            var authentication = session.Entry!.Authentication;
            Assert.NotNull(authentication);
            Assert.True(authentication!.EnterpriseLogin);
            Assert.Equal("OtherAdmin", authentication.EnterpriseUser);
            Assert.True(authentication.DesignerLogin);
            Assert.Equal("OtherAdmin", authentication.DesignerUser);
            Assert.NotNull(session.Passwords);
            Assert.Equal("s3cret", session.Passwords![PasswordRole.Enterprise]);
            Assert.Equal("s3cret", session.Passwords[PasswordRole.Designer]);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    }

    [AvaloniaFact]
    public void HandEditedDesignerValuesAreNotOverwritten()
    {
        var (dialog, session) = Open(Demo());
        try
        {
            var enterpriseLogin = Named<CheckBox>(dialog, EnterpriseLogin);
            var designerLogin = Named<CheckBox>(dialog, DesignerLogin);
            var enterpriseUser = Named<TextBox>(dialog, EnterpriseUser);
            var enterprisePassword = Named<TextBox>(dialog, EnterprisePassword);
            var designerUser = Named<TextBox>(dialog, DesignerUser);
            var designerPassword = Named<TextBox>(dialog, DesignerPassword);

            enterpriseLogin.IsChecked = true;
            enterpriseUser.Text = "Admin";
            Headless.Pump(() => designerUser.Text == "Admin");
            designerUser.Text = "CustomUser";
            enterpriseUser.Text = "LaterAdmin";
            Headless.Pump(() => designerUser.Text == "CustomUser");
            Assert.Equal("CustomUser", designerUser.Text);

            enterprisePassword.Text = "first";
            Headless.Pump(() => designerPassword.Text == "first");
            designerPassword.Text = "custom-password";
            enterprisePassword.Text = "second";
            Headless.Pump(() => designerPassword.Text == "custom-password");
            Assert.Equal("custom-password", designerPassword.Text);

            // A checkbox turned off by hand stays off for later input in the enterprise fields.
            designerLogin.IsChecked = false;
            enterpriseUser.Text = "ThirdAdmin";
            Headless.Pump(() => true);
            Assert.False(designerLogin.IsChecked == true);
            Assert.Equal("CustomUser", designerUser.Text);

            Click(ButtonNamed(dialog, "Сохранить"));
            Headless.Pump(() => session.Saves == 1 && !dialog.IsVisible);

            var authentication = session.Entry!.Authentication;
            Assert.NotNull(authentication);
            Assert.Equal("ThirdAdmin", authentication!.EnterpriseUser);
            Assert.Equal("CustomUser", authentication.DesignerUser);
            Assert.False(authentication.DesignerLogin);
            Assert.Equal("second", session.Passwords![PasswordRole.Enterprise]);
            Assert.Equal("custom-password", session.Passwords[PasswordRole.Designer]);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    }

    [AvaloniaFact]
    public void ClearingEnterpriseClearsOnlyAutoFilledDesignerValues()
    {
        var (dialog, session) = Open(Demo());
        try
        {
            var enterpriseLogin = Named<CheckBox>(dialog, EnterpriseLogin);
            var enterpriseUser = Named<TextBox>(dialog, EnterpriseUser);
            var enterprisePassword = Named<TextBox>(dialog, EnterprisePassword);
            var designerUser = Named<TextBox>(dialog, DesignerUser);
            var designerPassword = Named<TextBox>(dialog, DesignerPassword);

            enterpriseLogin.IsChecked = true;
            enterpriseUser.Text = "Admin";
            enterprisePassword.Text = "pw";
            Headless.Pump(() => designerUser.Text == "Admin" && designerPassword.Text == "pw");

            enterpriseUser.Text = "";
            enterprisePassword.Text = "";
            Headless.Pump(() => designerUser.Text == "" && designerPassword.Text == "");
            Assert.Equal("", designerUser.Text);
            Assert.Equal("", designerPassword.Text);

            Click(ButtonNamed(dialog, "Сохранить"));
            Headless.Pump(() => session.Saves == 1 && !dialog.IsVisible);
            // Empty passwords are not written to the vault, as before.
            Assert.Empty(session.Passwords!);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }

        // A manual designer value survives clearing the enterprise fields.
        var existing = Demo() with
        {
            Authentication = new AuthenticationSettings { EnterpriseLogin = true, EnterpriseUser = "Old", DesignerLogin = true, DesignerUser = "Kept" }
        };
        var (second, saved) = Open(existing);
        try
        {
            Named<TextBox>(second, EnterpriseUser).Text = "";
            Headless.Pump(() => true);
            Assert.Equal("Kept", Named<TextBox>(second, DesignerUser).Text);

            Click(ButtonNamed(second, "Сохранить"));
            Headless.Pump(() => saved.Saves == 1 && !second.IsVisible);
            Assert.Equal("Kept", saved.Entry!.Authentication!.DesignerUser);
        }
        finally { if (second.IsVisible) second.Close(); }
    }

    [AvaloniaFact]
    public void ExistingAuthenticationIsNotChangedOnOpenAndManualDesignerIsKept()
    {
        var existing = Demo() with
        {
            Authentication = new AuthenticationSettings { EnterpriseLogin = true, EnterpriseUser = "ent", DesignerLogin = true, DesignerUser = "des" }
        };
        var savedPasswords = new Dictionary<PasswordRole, string> { [PasswordRole.Enterprise] = "ep", [PasswordRole.Designer] = "dp" };
        var (dialog, session) = Open(existing, savedPasswords);
        try
        {
            var enterpriseUser = Named<TextBox>(dialog, EnterpriseUser);
            var enterprisePassword = Named<TextBox>(dialog, EnterprisePassword);
            var designerUser = Named<TextBox>(dialog, DesignerUser);
            var designerPassword = Named<TextBox>(dialog, DesignerPassword);

            Assert.Equal("ent", enterpriseUser.Text);
            Assert.Equal("des", designerUser.Text);
            Assert.Equal("ep", enterprisePassword.Text);
            Assert.Equal("dp", designerPassword.Text);

            // Opening and saving without edits changes nothing, neither settings nor passwords.
            Click(ButtonNamed(dialog, "Сохранить"));
            Headless.Pump(() => session.Saves == 1 && !dialog.IsVisible);
            Assert.Equal("ent", session.Entry!.Authentication!.EnterpriseUser);
            Assert.Equal("des", session.Entry.Authentication.DesignerUser);
            Assert.Empty(session.Passwords!);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }

        var (second, changed) = Open(existing, savedPasswords);
        try
        {
            Named<TextBox>(second, EnterpriseUser).Text = "ent2";
            Named<TextBox>(second, EnterprisePassword).Text = "ep2";
            Headless.Pump(() => true);
            Assert.Equal("des", Named<TextBox>(second, DesignerUser).Text);
            Assert.Equal("dp", Named<TextBox>(second, DesignerPassword).Text);

            Click(ButtonNamed(second, "Сохранить"));
            Headless.Pump(() => changed.Saves == 1 && !second.IsVisible);
            Assert.Equal("ent2", changed.Entry!.Authentication!.EnterpriseUser);
            Assert.Equal("des", changed.Entry.Authentication.DesignerUser);
            Assert.Equal("ep2", changed.Passwords![PasswordRole.Enterprise]);
            Assert.False(changed.Passwords.ContainsKey(PasswordRole.Designer));
        }
        finally { if (second.IsVisible) second.Close(); }
    }

    [AvaloniaFact]
    public void ExistingDesignerUserIsKeptButUntouchedCheckboxIsEnabledOnEnterpriseEdit()
    {
        var existing = Demo() with
        {
            Authentication = new AuthenticationSettings { EnterpriseLogin = true, EnterpriseUser = "ent", DesignerLogin = false, DesignerUser = "des" }
        };
        var (dialog, session) = Open(existing);
        try
        {
            var designerLogin = Named<CheckBox>(dialog, DesignerLogin);
            var designerUser = Named<TextBox>(dialog, DesignerUser);
            Assert.False(designerLogin.IsChecked == true);
            Assert.Equal("des", designerUser.Text);

            Named<TextBox>(dialog, EnterpriseUser).Text = "ent2";
            Headless.Pump(() => designerLogin.IsChecked == true);
            Assert.True(designerLogin.IsChecked == true);
            Assert.Equal("des", designerUser.Text);

            Click(ButtonNamed(dialog, "Сохранить"));
            Headless.Pump(() => session.Saves == 1 && !dialog.IsVisible);
            var authentication = session.Entry!.Authentication;
            Assert.NotNull(authentication);
            Assert.Equal("ent2", authentication!.EnterpriseUser);
            Assert.Equal("des", authentication.DesignerUser);
            Assert.True(authentication.DesignerLogin);
            Assert.Empty(session.Passwords!);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    }

    [AvaloniaFact]
    public void CancelDoesNotSaveChangedAuthentication()
    {
        var (dialog, session) = Open(Demo());
        try
        {
            Named<TextBox>(dialog, EnterpriseUser).Text = "Admin";
            Headless.Pump(() => Named<TextBox>(dialog, DesignerUser).Text == "Admin");
            Click(ButtonNamed(dialog, "Закрыть"));
            Headless.Pump(() => !dialog.IsVisible);
            Assert.Equal(0, session.Saves);
        }
        finally { if (dialog.IsVisible) dialog.Close(); }
    }
}
