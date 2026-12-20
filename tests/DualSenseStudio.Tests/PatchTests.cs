using DualSenseStudio.App.Models;
using System.Text;
using System.Text.Json;
using Xunit;

public class PatchTests
{
    [Fact]
    public void PublicLibraryRoundTrips()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"patches"),"*.json");
        Assert.True(files.Length >= 4);
        foreach (var file in files)
        {
            var patch = StudioPatchFile.Read(file);
            Assert.True(patch.Enabled);
            Assert.Equal(patch, StudioPatchFile.Decode(StudioPatchFile.Encode(patch)));
        }
    }

    [Fact]
    public void InvalidPatchDoesNotLoad()
    {
        var json = Encoding.UTF8.GetString(StudioPatchFile.Encode(new()));
        foreach (var invalid in new[] { "{}", "null", json.Replace("patch/1", "patch/9"),
            json.Replace("65,", "401,"), json.Replace("\"Bass\": 0,", ""), new string(' ',16385) })
            Assert.Throws<InvalidDataException>(() => StudioPatchFile.Decode(Encoding.UTF8.GetBytes(invalid)));
        foreach (var invalid in new[] { "{", json.Replace("\"Bass\":", "\"Bass\": 1, \"Bass\":"),
            json.Replace("Bass", "Other") })
            Assert.Throws<JsonException>(() => StudioPatchFile.Decode(Encoding.UTF8.GetBytes(invalid)));
    }
}
