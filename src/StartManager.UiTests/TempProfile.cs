using System.Text;
using StartManager.Core;

namespace StartManager.UiTests;

internal sealed class TempProfile : IDisposable
{
    public string Root { get; }
    public string SettingsPath { get; }
    public string ListPath { get; }

    public TempProfile(bool font22 = false, AppearanceTheme theme = AppearanceTheme.Light)
    {
        Root = Path.Combine(Path.GetTempPath(), "bn-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        SettingsPath = Path.Combine(Root, "library.json");
        ListPath = Path.Combine(Root, "ibases.v8i");

        var appearance = new AppearanceSettings { Theme = theme };
        if (font22)
        {
            appearance = appearance with
            {
                List = new FontPreference { Size = 22 },
                Interface = new FontPreference { Size = 22 },
                Headers = new FontPreference { Size = 22 },
                Dialogs = new FontPreference { Size = 22 }
            };
        }

        new LibraryStore(SettingsPath).Save(new Library
        {
            ListPath = ListPath,
            UpdateMode = UpdateMode.Off,
            Appearance = appearance
        });
        File.WriteAllText(ListPath, "[Nordwind]\nConnect=File=\"D:\\\\Bases\\\\Demo\";\n", new UTF8Encoding(false));
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch { }
    }
}
