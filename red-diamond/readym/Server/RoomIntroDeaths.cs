using Microsoft.Extensions.Logging;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Common.Events;
using OblivionMP.SDK.Serverside.World;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Events;
using ReadyM.SDK.Server.Dimensions;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;

namespace RedDiamond.Coop.Server;

public sealed partial class CampaignService
{
    internal bool StoryWitness(PlayerId player, FullAreaId area) =>
        travel?.State(player).Ready == true && players.GetCurrentArea(player) == area &&
        dimensions.GetPlayerDimension(player) == area.Dimension;
}

// The game's first ambush scripts kill Renault on the client. As in upstream
// IntroDeaths, mirror that specific outcome so the server does not revive her.
// All five vanilla references are repeated in every story world.
[Service]
public sealed partial class RoomIntroDeaths(CampaignService campaigns, IEntities entities,
    IDimensions dimensions, IServerEvents events, WorldRefs refs, ILogger logger)
{
    private const uint Renault = 0x32A15, First = 0x14A30, Second = 0x14A2C;
    private static readonly uint[] Ambush = [First, Second, 0x178C3, 0x178C4];
    private readonly HashSet<DimensionId> rooms = [];
    private readonly HashSet<FullAreaId> hits = [];
    private readonly Dictionary<DimensionId,long> cooldown = [];
    private long nextRecovery;

    private void Start() => events.OnPlayerJoinedArea += Joined;
    private void Stop() => events.OnPlayerJoinedArea -= Joined;

    private void Joined(PlayerId player, FullAreaId area)
    {
        if (area.Dimension != DimensionId.Main && area.Dimension != DimensionId.Shared)
            rooms.Add(area.Dimension);
    }

    private bool Local(Npc npc, DimensionId dimension, out FullAreaId area)
    {
        area = default;
        if (!npc.IsValid || npc.IsAwayFromOrigin) return false;
        var handle = ((IEntityShape)npc).Handle;
        if (dimensions.GetEntityDimension(handle) != dimension ||
            !dimensions.IsEntityOriginDimension(handle, dimension)) return false;
        if (entities.TryGetScope(in npc, out Cell cell)) area = cell.FullCellId.Area;
        else if (entities.TryGetScope(in npc, out Area scope)) area = scope.FullAreaId;
        else return false;
        return area.Dimension == dimension;
    }

    // Observe only applied damage. A blocked or cancelled hit must never
    // advance the scripted fight. Queue only an area, never a live NPC handle.
    [EventHandler(Stage.Observe)]
    public void AfterHit(in HealthChangedEvent e, EventContext ctx)
    {
        var room = ctx.Dimension;
        if (!rooms.Contains(room) || !(e.Amount < 0) || !e.Victim.TryAs(out Npc victim) || !victim.IsValid) return;
        uint target = victim.RefId;
        if (target is not (First or Second or Renault) || !Local(victim, room, out var area)) return;
        if (target == Renault && (e.Attacker is not { } source || !source.TryAs(out Npc attacker) ||
            !Local(attacker, room, out var from) || from != area || !Ambush.Contains((uint)attacker.RefId))) return;
        hits.Add(area);
    }

    private bool Witness(FullAreaId area)
    {
        foreach (var body in entities.Query<MainCharacter>().InDimension(area.Dimension))
            if (body.IsValid && campaigns.StoryWitness(body.PlayerId, area)) return true;
        return false;
    }

    private bool AmbushOver(FullAreaId area)
    {
        foreach (uint id in Ambush)
            if (!refs.TryFindNpc(id, area.Dimension, out var npc) ||
                !Local(npc, area.Dimension, out var here) || npc.RefId != id || here != area || !npc.IsDead) return false;
        return true;
    }

    private void Update()
    {
        long now = Environment.TickCount64;
        bool recovery = now >= nextRecovery;
        if (!recovery && hits.Count == 0) return;
        if (recovery) nextRecovery = now + 2000;
        foreach (var room in rooms)
        {
            if (now < cooldown.GetValueOrDefault(room) || !dimensions.Exists(room) ||
                !refs.TryFindNpc(Renault, room, out var captain) ||
                !Local(captain, room, out var area) || captain.RefId != Renault || captain.IsDead || captain.Hp <= 0) continue;
            if (!hits.Contains(area) && (!recovery || !AmbushOver(area))) continue;
            if (!Witness(area)) continue;
            cooldown[room] = now + 60000;
            captain.Hp = 0;
            logger.LogInformation("[Co-op] Mirrored Captain Renault's scripted ambush death in {Room}.", room);
        }
        hits.Clear();
    }
}
