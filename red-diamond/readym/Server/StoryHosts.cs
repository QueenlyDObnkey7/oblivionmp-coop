using System.Text.Json;

namespace RedDiamond.Coop.Server;

// Only the local supervisor starts a process. A browser supplies no paths, port,
// password or executable; every value here comes from the durable campaign.
internal sealed class StoryHosts(string root)
{
    internal sealed record Provision(Guid Id, int Capacity, int Slot, Guid Request, int MemberCount = 0);
    internal sealed record Reply(Guid Id, Guid Request, string? Connection, string? Password, string? Error, int Online = 0);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static bool Current(string path, int seconds)
    {
        var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
        return age >= TimeSpan.FromSeconds(-1) && age < TimeSpan.FromSeconds(seconds);
    }
    private static T? Read<T>(string file) where T : class
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return stream.Length > 2048 ? null : JsonSerializer.Deserialize<T>(stream, Json);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException)
        { return null; }
    }

    internal static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Json);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private string PathFor(string kind, Guid id) => Path.Combine(root,kind,id.ToString("N")+".json");

    internal int Online(Guid id, int capacity, int slot, int memberCount)
    {
        var file = PathFor("replies",id);
        if (!Current(file,12)) return 0;
        return Get(id,capacity,slot,memberCount,false) is { Error:null } r ? Math.Clamp(r.Online,0,capacity) : 0;
    }

    internal Reply? Get(Guid id, int capacity, int slot, int memberCount, bool start)
    {
        if (id == Guid.Empty || capacity is < 2 or > 4 || slot is < 0 or >= 24 || memberCount is < 0 or > 32)
            throw new InvalidDataException("Unknown room.");
        var file = PathFor("requests",id);
        var reply = PathFor("replies",id);
        var epoch = File.GetLastWriteTimeUtc(Path.Combine(root,"manager-session.json"));
        var ask = File.GetLastWriteTimeUtc(file) < epoch ? null : Read<Provision>(file);
        // The guest list is append-only. Each addition needs a fresh acknowledgement
        // from the supervisor before anyone can receive connection details.
        if (ask != null && ask.Id == id && ask.Request != Guid.Empty && ask.MemberCount == memberCount &&
            ask.Capacity == capacity && ask.Slot == slot)
        {
            if (Current(reply,12) && Read<Reply>(reply) is { } state &&
                state.Id == id && state.Request == ask.Request)
            {
                if (state.Error == null && !string.IsNullOrWhiteSpace(state.Connection) &&
                    !string.IsNullOrWhiteSpace(state.Password)) return state;
                if (state.Error == null) return null;
                if (!start || Current(reply,2)) return state;
            }
            else if (Current(file,60)) return null;
        }
        if (!start) return new(id,Guid.Empty,null,null,"Room startup expired.");
        Write(file,new Provision(id,capacity,slot,Guid.NewGuid(),memberCount));
        return null;
    }
}
