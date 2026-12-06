using System.Text.Json;
using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Players;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Server.Events;
namespace RedDiamond.Coop.Server;

internal sealed record Campaign(Guid Id, string Name, int Capacity, DateTimeOffset Updated, string Owner);
internal sealed record Request(string? Name, int Capacity, Guid Id);

[Service]
public sealed partial class CampaignService(IDimensions dimensions, IPlayers players, IServerEvents events)
{
    private readonly string root = Path.GetFullPath(Path.Combine("data", "red-diamond-coop"));
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private List<Campaign> rooms = [];
    private readonly Dictionary<PlayerId,(Guid Room, DimensionId Dimension)> active = [];
    private readonly Dictionary<PlayerId,long> previousRequest = [];
    private bool enabled;

    private void Start()
    {
        // Deliberately inert unless a NEW isolated server opts in.
        enabled = File.Exists(Path.Combine(root, "isolated-test-only"));
        if (!enabled) return;
        var file = Path.Combine(root,"campaigns.json");
        if (File.Exists(file))
            rooms = JsonSerializer.Deserialize<List<Campaign>>(File.ReadAllText(file), Json)
                ?? throw new InvalidDataException("Campaign catalog is invalid.");
        events.OnPlayerDisconnected += OnDisconnected;
    }
    private void Stop()
    {
        if (enabled) events.OnPlayerDisconnected -= OnDisconnected;
    }
    private void OnDisconnected(Player player, Guid account, LiteNetLib.DisconnectReason reason)
    {
        active.Remove(player.PlayerId);
        previousRequest.Remove(player.PlayerId);
    }
    private void Save(List<Campaign> snapshot)
    {
        var file=Path.Combine(root,"campaigns.json");
        using (var stream = new FileStream(file+".tmp",FileMode.Create,FileAccess.Write,FileShare.None))
        {
            JsonSerializer.Serialize(stream,snapshot,Json);
            stream.Flush(flushToDisk:true);
        }
        File.Move(file+".tmp",file,true);
        rooms=snapshot;
    }
    private object Card(Campaign room, string account) => new {
        room.Id, room.Name, room.Capacity, room.Updated,
        owned=room.Owner==account,
        active=active.Values.Count(r=>r.Room==room.Id)
    };

    internal (bool Ok, string Payload) Handle(PlayerId player,string action,string payload)
    {
        static (bool,string) Error(string message) => (false,message);
        static (bool,string) Ok(object result) => (true,JsonSerializer.Serialize(result,Json));
        if (!enabled) return Error("Co-op rooms are enabled only on a dedicated test instance.");
        if (players.GetReadyMId(player) is not { } accountId) return Error("Waiting for the ReadyM account.");
        string account=accountId.ToString()!;
        if (payload.Length>512) return Error("Request too large.");
        var now=Environment.TickCount64;
        if (previousRequest.TryGetValue(player,out var previous) && now-previous < 350)
            return Error("Too many requests. Try again in a moment.");
        previousRequest[player]=now;
        try
        {
            if (action=="rooms") return Ok(new { rooms=rooms.OrderByDescending(r=>r.Updated).Select(r=>Card(r,account)).ToArray() });
            if (action=="arrival")
            {
                bool ready=active.TryGetValue(player,out var current) && dimensions.GetCurrentDimension(player)==current.Dimension;
                return Ok(new { ready });
            }
            if (action=="leave")
            {
                if (active.ContainsKey(player))
                {
                    dimensions.SetPlayerDimension(player,DimensionId.Main);
                    active.Remove(player);
                }
                return Ok(new { });
            }
            if (action is not ("create" or "resume")) return Error("Unknown lobby action.");
            if (active.ContainsKey(player)) return Error("Return to the lobby before switching campaigns.");
            if (players.GetCurrentArea(player) is not { }) return Error("Waiting for the game to load. Try again in a moment.");
            var req=JsonSerializer.Deserialize<Request>(payload,Json);
            if (req is null) return Error("Invalid campaign request.");
            Campaign room;
            if (action=="create")
            {
                string name=req.Name?.Trim()??"";
                if (name.Length is <1 or >48 || name.Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format) || req.Capacity is <2 or >4)
                    return Error("Choose a valid name and party size.");
                if (rooms.Count>=24 || rooms.Count(r=>r.Owner==account)>=4)
                    return Error("Campaign limit reached.");
                room=new(Guid.NewGuid(),name,req.Capacity,DateTimeOffset.UtcNow,account);
                // Reserve the durable name before any player can enter.
                Save([..rooms,room]);
            }
            else
            {
                var saved=rooms.Find(r=>r.Id==req.Id);
                if (saved is null) return Error("Campaign not found.");
                if (active.Values.Count(r=>r.Room==saved.Id)>=saved.Capacity) return Error("This party is full.");
                room=saved with { Updated=DateTimeOffset.UtcNow };
                Save(rooms.Select(r=>r.Id==room.Id?room:r).ToList());
            }
            var key="rd-coop-"+room.Id.ToString("N");
            if (!dimensions.TryFind(key,out var dimension))
                dimension=dimensions.Create(new DimensionOptions {
                    Name=key, Parent=DimensionId.Main, Seed=true,
                    Persistent=true, DeleteWhenEmpty=false
                });
            dimensions.SetPlayerDimension(player,dimension);
            active[player]=(room.Id,dimension);
            return Ok(Card(room,account));
        }
        catch (JsonException) { return Error("Invalid campaign request."); }
        catch (IOException) { return Error("Campaign storage is unavailable."); }
        catch (UnauthorizedAccessException) { return Error("Campaign storage is unavailable."); }
        catch (InvalidOperationException) { return Error("Room transition unavailable. The saved campaign remains in the lobby."); }
    }
}
