using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using TimeTwin.Core.Services;

namespace TimeTwin.Platform.Windows.Clipboard;

/// <summary>
/// Saves and loads a clipboard snapshot as a folder: one <c>.bin</c> file for each format, and a
/// <c>manifest.json</c> file with the format IDs and names. The capture tool and the tests use it.
/// </summary>
public static class ClipboardFixture
{
    public const string ManifestFile = "manifest.json";

    public static void Save(ClipboardSnapshot snapshot, string folder)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Directory.CreateDirectory(folder);
        var entries = new List<FixtureEntry>();
        for (var i = 0; i < snapshot.Formats.Count; i++)
        {
            var format = snapshot.Formats[i];
            var file = $"{i:D2}-{SafeName(format.Name)}.bin";
            File.WriteAllBytes(Path.Combine(folder, file), format.Data);
            entries.Add(new FixtureEntry(format.Id, format.Name, file));
        }

        var json = JsonSerializer.Serialize(new FixtureManifest(entries), FixtureJsonContext.Default.FixtureManifest);
        File.WriteAllText(Path.Combine(folder, ManifestFile), json);
    }

    public static ClipboardSnapshot Load(string folder)
    {
        var json = File.ReadAllText(Path.Combine(folder, ManifestFile));
        var manifest = JsonSerializer.Deserialize(json, FixtureJsonContext.Default.FixtureManifest)
                       ?? throw new InvalidDataException("The fixture manifest is empty.");
        return new ClipboardSnapshot(manifest.Formats
            .Select(e => new ClipboardFormat(e.Id, e.Name, File.ReadAllBytes(Path.Combine(folder, e.File))))
            .ToList());
    }

    private static string SafeName(string name)
    {
        var chars = name.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray();
        return new string(chars);
    }
}

public sealed record FixtureEntry(uint Id, string Name, string File);

public sealed record FixtureManifest(IReadOnlyList<FixtureEntry> Formats);

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FixtureManifest))]
internal sealed partial class FixtureJsonContext : JsonSerializerContext;
