using System.IO;
using System.Text.Json;

namespace DualSenseStudio.App.Models;

public static class StudioPatchFile
{
    private const string Format = "DualSenseStudio/patch/1";
    private const int Limit = 16 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        MaxDepth = 4,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };
    private sealed record Document(string Format, StudioPatch Patch);
    public static byte[] Encode(StudioPatch patch) =>
        JsonSerializer.SerializeToUtf8Bytes(new Document(Format, patch.Safe()), Options);

    public static StudioPatch Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > Limit) throw new InvalidDataException();
        var doc = JsonSerializer.Deserialize<Document>(bytes, Options);
        if (doc is not { Format: Format, Patch: not null } || doc.Patch != doc.Patch.Safe())
            throw new InvalidDataException();
        using var json = JsonDocument.Parse(bytes.ToArray());
        // Require every setting, even those with an optional constructor default.
        if (json.RootElement.GetProperty("Patch").GetPropertyCount() !=
            JsonSerializer.SerializeToElement(doc.Patch, Options).GetPropertyCount())
            throw new InvalidDataException();
        return doc.Patch;
    }

    public static StudioPatch Read(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > Limit) throw new InvalidDataException();
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return Decode(data);
    }
}
