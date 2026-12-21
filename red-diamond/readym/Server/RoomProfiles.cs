using System.Text.Json;
using System.Text.Json.Serialization;

namespace RedDiamond.Coop.Server;

// Only server-resolved IDs form paths. Never move or rename a live ReadyM save.
internal sealed class RoomProfiles(string root)
{
    internal sealed record Position(string Area,float X,float Y,float Z,float Yaw);
    internal sealed record Profile(Guid Room,Guid Account,string Actor,Position? Place,int Schema = 1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private string PathFor(Guid room, Guid account)
    {
        if (account == Guid.Empty) throw new InvalidDataException();
        return Path.Combine(root, "room-characters",room == Guid.Empty ? "origin" : room.ToString("N"),
            account.ToString("N")+".json");
    }

    private static void Check(Profile row, Guid room, Guid account)
    {
        if (row.Room != room || row.Account != account || row.Schema != 1 ||
            string.IsNullOrWhiteSpace(row.Actor) || row.Actor.Length > 4194304 ||
            (room == Guid.Empty && row.Place != null)) throw new InvalidDataException("Wrong character record.");
        if (row.Place is { } p && (string.IsNullOrWhiteSpace(p.Area) || p.Area.Length>255 ||
            p.Area.Any(char.IsControl) || !float.IsFinite(p.X) || !float.IsFinite(p.Y) ||
            !float.IsFinite(p.Z) || !float.IsFinite(p.Yaw))) throw new InvalidDataException("Invalid spawn.");
    }

    private Profile? Read(Guid room, Guid account)
    {
        try
        {
            using var stream = File.OpenRead(PathFor(room,account));
            if (stream.Length > 32L*1024*1024) throw new InvalidDataException("Oversized character record.");
            var row = JsonSerializer.Deserialize<Profile>(stream,Json) ?? throw new InvalidDataException();
            Check(row,room,account);
            return row;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    // Capture the account's untouched starting character once, before its first campaign.
    // A missing seed for an account with progress must never clone a played character.
    internal Profile Origin(Guid account, Func<string> capture, bool returning)
    {
        if (Read(Guid.Empty,account) is { } origin) return origin;
        string directory = Path.Combine(root,"room-characters");
        if (returning || (Directory.Exists(directory) && Directory.EnumerateDirectories(directory)
            .Any(d => File.Exists(Path.Combine(d,account.ToString("N")+".json")))))
            throw new InvalidDataException("Starting character missing. Restore the campaign backup.");
        var initial = new Profile(Guid.Empty,account,capture(),null);
        Check(initial,Guid.Empty,account);
        StoryHosts.Write(PathFor(Guid.Empty,account),initial);
        return initial;
    }

    internal Profile? Find(Guid room, Guid account)
    {
        if (room == Guid.Empty) throw new InvalidDataException();
        return Read(room,account);
    }

    internal void Save(Profile row)
    {
        if (row.Room == Guid.Empty || row.Account == Guid.Empty) throw new InvalidDataException();
        Check(row,row.Room,row.Account);
        StoryHosts.Write(PathFor(row.Room,row.Account),row);
    }
}
