using System.Text.Json;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

public sealed class RegressionTests
{
    [Fact]
    public async Task CoreInputHapticsAndBridgePipeline()
    {
        await Program.Main(["--ci"]);
    }

    [Fact]
    public void UsbIpVirtualControllerProtocol()
    {
        UsbIpChecks.Run((ok, msg) => Assert.True(ok, msg));
    }

    [Fact]
    public void XboxGipProtocolAndFraming()
    {
        XboxGipChecks.Run((ok, msg) => Assert.True(ok, msg));
    }

    [Fact]
    public void HapticStudioDspEnvelopeAndMemoryBudget()
    {
        StudioChecks.Run((ok, msg) => Assert.True(ok, msg));
    }

    [Fact]
    public void DsuMotionServerTriggersSettingsAndLocalization()
    {
        FeatureChecks.Run((ok, msg) => Assert.True(ok, msg));
    }

    [Fact]
    public void LegacyGenericPadDataAndCoversMigrateCleanly()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "dss-migrate-" + Guid.NewGuid().ToString("N"));
        var legacy = Path.Combine(tempRoot, "GenericPad");
        var target = Path.Combine(tempRoot, "DualSenseStudio");
        try
        {
            Directory.CreateDirectory(Path.Combine(legacy, "covers"));
            File.WriteAllText(Path.Combine(legacy, "settings.json"), JsonSerializer.Serialize(new AppSettings(RumblePercent: 77)));
            File.WriteAllText(Path.Combine(legacy, "known-games.json"), """{ "nativeGames": ["customgame"] }""");
            var oldCover = Path.Combine(legacy, "covers", "returnal-1.png");
            File.WriteAllBytes(oldCover, [1, 2, 3, 4]);
            var entries = new[] { new GameEntry("Returnal", Mode: 1, Profile: 2, Learned: 1, CoverPath: oldCover) };
            File.WriteAllText(Path.Combine(legacy, "games.json"), JsonSerializer.Serialize(entries));

            Assert.True(AppPaths.MigrateIfNeeded(target, legacy));
            Assert.Equal(77, new SettingsStore(Path.Combine(target, "settings.json")).Load().RumblePercent);
            Assert.True(File.Exists(Path.Combine(target, "known-games.json")));
            var expectedCover = Path.Combine(target, "covers", "returnal-1.png");
            Assert.True(File.Exists(expectedCover));

            var migratedGames = JsonSerializer.Deserialize<GameEntry[]>(File.ReadAllText(Path.Combine(target, "games.json")));
            Assert.NotNull(migratedGames);
            Assert.Single(migratedGames!);
            Assert.Equal(expectedCover, migratedGames[0].CoverPath);

            new SettingsStore(Path.Combine(target, "settings.json")).Save(new AppSettings(RumblePercent: 99));
            Assert.False(AppPaths.MigrateIfNeeded(target, legacy));
            Assert.Equal(99, new SettingsStore(Path.Combine(target, "settings.json")).Load().RumblePercent);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }
}
