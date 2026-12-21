using System.Text.Json;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Players;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Server.Events;
namespace CoopQuestSync.Server;

// Each story process is a single campaign. The supervisor writes a new membership
// snapshot before handing out a connection, including for public drop-ins.
[Service]
public sealed partial class StoryAdmission(QuestSyncConfig config, IServerEvents events, IPlayers players, ILogger log)
{
    // Native quest sessions must start and end from this decision, never from a
    // second raw connect handler. ReadyM can finish a kick on a later tick.
    internal event Action<Player, Guid>? Admitted;
    internal event Action<Player, Guid, LiteNetLib.DisconnectReason>? Departed;
    private readonly Dictionary<PlayerId, Guid> present = [];
    private readonly string folder = Directory.GetCurrentDirectory();
    private Guid room, boot;
    private long next;
    private int limit;
    private sealed record Access(Guid Room, Guid Boot, int Capacity, Guid[] Members);
    private Access? Read()
    {
        using var file = new FileStream(Path.Combine(folder,"room-access.json"),FileMode.Open,FileAccess.Read,
            FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<Access>(file,JsonSerializerOptions.Web);
    }
    private void Start()
    {
        if (!config.NativeCampaign) return;
        var data = Read();
        if (data == null || data.Room == Guid.Empty || data.Boot == Guid.Empty ||
            data.Capacity is <2 or >4 || data.Members is not {Length: >0 and <=33} ||
            !Guid.TryParseExact(new DirectoryInfo(folder).Name,"N",out var expected) || expected != data.Room)
            throw new InvalidDataException("Invalid story room identity.");
        room = data.Room;
        boot = data.Boot;
        limit = data.Capacity;
        events.OnPlayerConnected += Enter;
        events.OnPlayerDisconnected += Exit;
        log.LogInformation("[Story] Campaign admission active. Capacity {Capacity}.", limit);
    }
    private void Stop()
    {
        if (room == Guid.Empty) return;
        events.OnPlayerConnected -= Enter;
        events.OnPlayerDisconnected -= Exit;
        present.Clear();
        room = Guid.Empty;
    }
    private void Enter(Player player, Guid account)
    {
        if (present.TryGetValue(player.PlayerId, out var current) && current == account) return;
        Access? list = null;
        try { list = Read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        { log.LogWarning("[Story] Room membership unreadable. Refusing the join."); }
        if (room == Guid.Empty || account == Guid.Empty || present.Count >= limit ||
            present.ContainsKey(player.PlayerId) || present.ContainsValue(account) ||
            list is null || list.Room != room || list.Boot != boot || list.Capacity != limit ||
            list.Members is not { Length: >0 and <=33 } || !list.Members.Contains(account) ||
            Admitted is not { } accept)
        {
            players.Kick(player.PlayerId);
            return;
        }
        present.Add(player.PlayerId, account);
        next = 0;
        accept(player, account);
    }
    private void Exit(Player player, Guid account, LiteNetLib.DisconnectReason reason)
    {
        // A rejected connection (or stale disconnect after ID reuse) owns no seat.
        if (!present.TryGetValue(player.PlayerId, out var current) || current != account) return;
        present.Remove(player.PlayerId);
        next = 0;
        Departed?.Invoke(player, account, reason);
    }
    private void Update()
    {
        if (room == Guid.Empty || Environment.TickCount64 < next) return;
        next = Environment.TickCount64 + 2500;
        var path = Path.Combine(folder,"room-live.json");
        try
        {
            File.WriteAllText(path+".tmp",JsonSerializer.Serialize(new { Room=room, Boot=boot, Online=present.Count }));
            File.Move(path+".tmp",path,true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { log.LogWarning("[Story] Couldn't report room readiness."); }
    }
}
