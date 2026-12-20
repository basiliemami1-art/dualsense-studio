using System.Text.Json;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

/// <summary>
/// The console regression run (the same one CI and <c>dotnet run -- --ci</c> use), executed once per test
/// process. Each check becomes its own xUnit case, so a report lists every check and one failure does not
/// stop the ones after it.
/// </summary>
internal static class RegressionRun
{
    public sealed record Outcome(string Name, bool Passed);

    private static readonly Lazy<(IReadOnlyList<Outcome> Checks, Exception? Crash)> Result = new(() =>
    {
        var checks = new List<Outcome>();
        Exception? crash = null;
        Program.Observer = (ok, name) => checks.Add(new Outcome(name, ok));
        // Task.Run keeps the run off xUnit's synchronization context.
        try { Task.Run(() => Program.Main(["--ci"])).GetAwaiter().GetResult(); }
        catch (Exception e) { crash = e; }
        finally { Program.Observer = null; }
        return (checks, crash);
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    public static IReadOnlyList<Outcome> Checks => Result.Value.Checks;
    public static Exception? Crash => Result.Value.Crash;
}

public sealed class RegressionTests
{
    public static TheoryData<int, string> Checks()
    {
        var data = new TheoryData<int, string>();
        var checks = RegressionRun.Checks;
        for (var i = 0; i < checks.Count; i++) data.Add(i + 1, checks[i].Name);
        return data;
    }

    // Numbered, because a few names carry measured values and a handful of names repeat.
    [Theory]
    [MemberData(nameof(Checks))]
    public void Check(int number, string name)
    {
        var checks = RegressionRun.Checks;
        Assert.True(number <= checks.Count, $"Check {number} ({name}) did not run; the run recorded {checks.Count}.");
        var outcome = checks[number - 1];
        Assert.True(outcome.Passed, $"#{number} {outcome.Name}");
    }

    [Fact]
    public void RunCompletesWithoutException()
    {
        _ = RegressionRun.Checks;
        Assert.True(RegressionRun.Crash is null, $"The run stopped after {RegressionRun.Checks.Count} checks: {RegressionRun.Crash}");
        Assert.True(RegressionRun.Checks.Count >= 250, $"Only {RegressionRun.Checks.Count} checks ran.");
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
