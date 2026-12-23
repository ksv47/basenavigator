using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class ServiceFilesTests
{
    [Fact]
    public void StartConfigsAreTheUserThenTheCommonFileWithMenuLabels()
    {
        var configs = PlatformCatalog.StartConfigs();
        Assert.Equal(PlatformCatalog.StartConfigFiles().ToArray(), configs.Select(x => x.Path).ToArray());
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(["1CEStart.cfg (Roaming)", "1CEStart.cfg (ProgramData)"], configs.Select(x => x.Label).ToArray());
            Assert.All(configs, x => Assert.EndsWith(Path.Combine("1C", "1CEStart", "1CEStart.cfg"), x.Path));
        }
        else
        {
            Assert.Equal(["1cestart.cfg (пользовательский)", "1cestart.cfg (общий)"], configs.Select(x => x.Label).ToArray());
            Assert.EndsWith(Path.Combine(".1C", "1cestart", "1cestart.cfg"), configs[0].Path);
            Assert.Equal("/opt/1cv8/common/1cestart.cfg", configs[1].Path);
        }
    }
}
