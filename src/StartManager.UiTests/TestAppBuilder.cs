using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using StartManager;

[assembly: AvaloniaTestApplication(typeof(StartManager.UiTests.TestAppBuilder))]

namespace StartManager.UiTests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia()
            .WithInterFont();
}
