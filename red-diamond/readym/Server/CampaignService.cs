using Microsoft.Extensions.Logging;
using OblivionMP.SDK.Serverside.Items;
using OblivionMP.SDK.Serverside.World;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Common.Events;
using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Players;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;
namespace RedDiamond.Coop.Server;

[Service]
public sealed partial class CampaignService(IDimensions dimensions, IPlayers players,
    IServerEvents events, IEntities entities, INetworkedEvents network, Inventories inventories, SpawnPoints spawns,
    RoomIntroRpc intro, ILogger logger)
{
    private CampaignRooms<PlayerId, DimensionId>? rooms;
    private RoomTravel? travel;
    private long nextCheck;

    private void Start()
    {
        var root = Path.GetFullPath(Path.Combine("data", "red-diamond-coop"));
        var world = new World(dimensions,players,entities,network);
        if (File.Exists(Path.Combine(root,"seamless-worlds")))
            travel = new(root,world,spawns,inventories,intro,logger);
        rooms = new(root,world,travel);
        rooms.Load();
        events.OnPlayerDisconnected += OnDisconnected;
        events.OnPlayerJoinedArea += OnJoined;
    }
    private void Stop()
    {
        events.OnPlayerDisconnected -= OnDisconnected;
        events.OnPlayerJoinedArea -= OnJoined;
        travel?.Dispose();
        travel = null;
        rooms = null;
    }
    private void OnDisconnected(Player player, Guid account, LiteNetLib.DisconnectReason reason)
        => rooms?.Disconnect(player.PlayerId,account);
    private void OnJoined(PlayerId player, FullAreaId area)
    {
        if (area.Dimension == dimensions.GetPlayerDimension(player))
        {
            travel?.Joined(player);
            rooms?.Joined(player, area.Area.ToManaged());
        }
    }

    private void Update()
    {
        if (Environment.TickCount64 < nextCheck) return;
        nextCheck = Environment.TickCount64 + (travel == null ? 750 : 400);
        rooms?.Tick();
    }
    internal (bool Ok, string Payload) Handle(PlayerId player, string action, string payload)
        => rooms?.Handle(player, action, payload) ?? (false, "The lobby is starting.");

    internal sealed class World(IDimensions dimensions, IPlayers players, IEntities entities,
        INetworkedEvents network) : ICampaignWorld<PlayerId, DimensionId>
    {
        public long Now => Environment.TickCount64;
        public DimensionId Main => DimensionId.Main;
        public Guid? Account(PlayerId player) => players.GetReadyMId(player);
        public DimensionId Resolve(Guid room)
        {
            var key = "rd-coop-" + room.ToString("N");
            if (dimensions.TryFind(key, out var id)) return id;
            return dimensions.Create(new DimensionOptions {
                Name = key, Parent = Main, Seed = true, Persistent = true, DeleteWhenEmpty = false
            });
        }

        // ReadyM already requests a world reload on a dimension change.
        public void Move(PlayerId player, DimensionId target) => dimensions.SetPlayerDimension(player, target);

        // GetCurrentDimension falls back to the assignment during loading.
        // Wait for a real area and for the player's character to belong to it.
        internal bool Located(PlayerId player, DimensionId target, out MainCharacter body, out FullAreaId actual)
        {
            actual = default;
            body = default;
            if (players.GetCurrentArea(player) is not { } here || here.Dimension != target ||
                dimensions.GetPlayerDimension(player) != target ||
                !entities.TryLookup(player, out body) || !body.IsValid) return false;
            actual = here;
            return entities.TryGetScope(in body, out Cell cell)
                ? cell.FullCellId.Area == here
                : entities.TryGetScope(in body, out Area area) && area.FullAreaId == here;
        }
        public bool Present(PlayerId player, DimensionId target) => Located(player, target, out _, out _);
        public string? Area(PlayerId player, DimensionId target)
            => Located(player, target, out _, out var here) ? here.Area.ToManaged() : null;
        public CampPoint? Standing(PlayerId player, DimensionId target)
        {
            if (!Located(player, target, out var body, out var here) ||
                body.IsDead || body.InCombat || body.Hp <= 0) return null;
            return new(here.Area.ToManaged(), body.Position, body.Rotation);
        }
        public void Travel(PlayerId player, DimensionId target, CampPoint spot)
        {
            if (Standing(player, target) is null || !entities.TryLookup(player, out Player p) || !p.IsValid)
                throw new InvalidOperationException("Player left the campaign.");
            var destination = new AreaId(spot.Area);
            if (destination == AreaId.Invalid || dimensions.ResolveArea(target, destination).Dimension != target)
                throw new InvalidOperationException("Camp is outside this dimension.");
            network.RaiseIn(target, new PlayerTeleportEvent {
                Player = p, Area = destination, Position = spot.Position, Rotation = spot.Yaw
            });
        }
    }
}
