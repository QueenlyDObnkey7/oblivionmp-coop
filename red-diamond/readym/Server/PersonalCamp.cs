using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RedDiamond.Coop.Server;

internal sealed record CampPoint(string Area, Vector3 Position, float Yaw);

// A personal position bookmark. Never read or replace the engine's player save.
internal sealed class PersonalCamp(string root)
{
    private const int Version = 1;
    private readonly string directory = Path.Combine(Path.GetFullPath(root), "camps");

    // Vector3 exposes fields, which System.Text.Json normally omits. Keep the
    // on-disk coordinates explicit and reject missing values instead of using 0.
    private sealed record Entry(int Version, Guid Room, Guid Account, string Area,
        float X, float Y, float Z, float Yaw);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private string PathFor(Guid room, Guid account)
    {
        if (room == Guid.Empty || account == Guid.Empty)
            throw new InvalidDataException("The campaign and account must both be known.");
        return Path.Combine(directory, room.ToString("N"), account.ToString("N") + ".json");
    }

    private static void Validate(Entry point)
    {
        if (string.IsNullOrWhiteSpace(point.Area) || point.Area.Any(char.IsControl)
            || Encoding.UTF8.GetByteCount(point.Area) > 255
            || !float.IsFinite(point.X) || !float.IsFinite(point.Y)
            || !float.IsFinite(point.Z) || !float.IsFinite(point.Yaw))
            throw new InvalidDataException("Invalid camp location.");
    }

    public string? Location(Guid room, Guid account) => Read(room, account)?.Area;

    public CampPoint? Read(Guid room, Guid account)
    {
        string path = PathFor(room, account);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            if (stream.Length > 4096) throw new InvalidDataException("Oversized camp record.");
            var entry = JsonSerializer.Deserialize<Entry>(stream, Json);
            if (entry is null || entry.Version != Version || entry.Room != room || entry.Account != account)
                throw new InvalidDataException("Camp version, campaign or account mismatch.");
            Validate(entry);
            return new(entry.Area, new(entry.X, entry.Y, entry.Z), entry.Yaw);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (JsonException ex) { throw new InvalidDataException("Invalid camp record.", ex); }
    }

    public void Mark(Guid room, Guid account, string area, Vector3 position, float yaw)
    {
        string path = PathFor(room, account);
        var entry = new Entry(Version, room, account, area, position.X, position.Y, position.Z, yaw);
        Validate(entry);
        // Refuse to overwrite foreign, corrupt, or newer data. An unreadable
        // bookmark must never be mistaken for a missing one.
        var existing = Read(room, account);
        if (existing == new CampPoint(area, position, yaw)) return;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, entry, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: existing is not null);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
