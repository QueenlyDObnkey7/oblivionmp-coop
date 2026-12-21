using Microsoft.Extensions.Logging;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Common.Archetypes.Mixins;
using ReadyM.Api.Idents;
using ReadyM.Relay.Common.Oblivion;
using ReadyM.Relay.Common.Oblivion.ECS.Values;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Server.Entities;
using CellScope = ReadyM.SDK.Archetypes.Core.Cell;

namespace CoopQuestSync.Server;

/// <summary>
/// Shopkeepers back at their counter while their shop is open (setting <see cref="CoopSettings.ShopKeepers"/>).
///
/// OblivionMP runs an NPC's daily schedule only in a game that has the NPC loaded; with nobody near, the server keeps
/// the NPC where a game last left it. In the Imperial City Market District a shop's upstairs is a room of its own, so a
/// shopkeeper a player's game saw going up to bed stayed up there, and the shop had nobody behind the counter in the
/// day (2026-12-02). The server's door schedule (the seed loader) decides when a shop is open, as the plugin's shop
/// scripts do. While one of its street doors is unlocked, a seller (<see cref="TokenMap.Shops"/>, from the game's own
/// "offers services" packages) who is in another room is moved to the spot they sell from, the way OblivionMP itself
/// moves an NPC that walked through a door: the same NPC, no copy. Only while no player is in the shop or in the room
/// the seller is in, so nobody sees it happen. At night they stay at the counter, as in the other towns.
/// </summary>
[Service]
public sealed partial class ShopKeepers(IEntities entities, QuestTokenSync sync, ILogger logger)
{
    private const float TickSeconds = 5f;
    /// <summary>A seller is moved at most this often, in case the move doesn't take.</summary>
    private const float RetrySeconds = 120f;

    private float _elapsed;
    private float _clock;
    private readonly Dictionary<uint, float> _movedAt = new();
    private readonly HashSet<uint> _warned = new();
    private bool _announced;

    private TokenMap Map => sync.Map;

    private void Update()
    {
        _elapsed += Time.DeltaTime;
        _clock += Time.DeltaTime;
        if (_elapsed < TickSeconds)
            return;
        _elapsed = 0;
        if (!sync.Settings.ShopKeepers || Map.Shops.Count == 0)
            return;
        if (!_announced)
        {
            _announced = true;
            logger.LogInformation("[QuestSync] Shopkeepers: {Shops} shops with {Keepers} sellers are put back at their counter while their door is open.",
                Map.Shops.Count, Map.Shops.Sum(s => s.Keepers.Count));
        }

        var doors = new Dictionary<uint, bool>();
        foreach (var door in entities.Query<Door>().InDimension(DimensionId.Main))
            doors[door.RefId] = door.IsLocked;
        var masters = new Dictionary<FullCellId, PlayerId>();
        foreach (var cell in entities.Query<CellScope>().InDimension(DimensionId.Main))
            masters[cell.FullCellId] = cell.MasterClient;
        var wanted = new Dictionary<uint, (TokenMap.Shop Shop, TokenMap.ShopKeeper Keeper)>();
        foreach (var shop in Map.Shops)
            if (shop.Doors.Any(d => doors.TryGetValue(d, out var locked) && !locked))
                foreach (var keeper in shop.Keepers)
                    wanted[keeper.Ref] = (shop, keeper);
        if (wanted.Count == 0)
            return;
        var found = new List<(Npc Npc, TokenMap.Shop Shop, TokenMap.ShopKeeper Keeper)>();
        foreach (var npc in entities.Query<Npc>().InDimension(DimensionId.Main))
            if (wanted.TryGetValue(npc.RefId, out var w))
                found.Add((npc, w.Shop, w.Keeper));

        bool Occupied(FullCellId cell) => masters.TryGetValue(cell, out var m) && m != PlayerId.Server && m != PlayerId.Invalid;

        foreach (var (npc, shop, keeper) in found)
        {
            var name = keeper.EditorId ?? $"{keeper.Ref:X8}";
            var counter = new FullCellId(FullAreaId.InMain(OblivionAreaIds.BuildInterior(shop.Cell)), OblivionCellIds.Interior);
            var now = npc.Cell;
            if (now == counter)
            {
                if (_movedAt.Remove(keeper.Ref))
                    logger.LogInformation("[QuestSync] Shopkeepers: {Keeper} is back in {Shop}.", name, shop.EditorId);
                continue;
            }
            if (npc.IsDead || npc.IsDisabled || !masters.ContainsKey(counter) || Occupied(now) || Occupied(counter))
                continue;
            if (_movedAt.TryGetValue(keeper.Ref, out var at))
            {
                if (_clock - at < RetrySeconds)
                    continue;
                if (_warned.Add(keeper.Ref))
                    logger.LogWarning("[QuestSync] Shopkeepers: {Keeper} didn't reach {Shop} (still in {Cell}); trying again every {Seconds} s.",
                        name, shop.EditorId, now, RetrySeconds);
            }
            try
            {
                npc.As<ParentCell>().Kind = ParentCellKind.Interior;
                npc.As<CellHandoffTarget>().Cell = counter;
                npc.Position = TesUnrealSpace.ToUnrealLocation(keeper.Position);
                npc.Rotation = TesUnrealSpace.ToUnrealYawDegrees(keeper.RotationZ);
                _movedAt[keeper.Ref] = _clock;
                logger.LogInformation("[QuestSync] Shopkeepers: {Keeper} was in {Cell} while {Shop} is open: moved to the counter.",
                    name, now, shop.EditorId);
            }
            catch (Exception e)
            {
                _movedAt[keeper.Ref] = _clock;
                logger.LogWarning("[QuestSync] Shopkeepers: couldn't move {Keeper} to {Shop}: {Error}", name, shop.EditorId, e.Message);
            }
        }
    }

    /// <summary>For /coop status: where each seller of the shops is, and whether their shop is open.</summary>
    public string Describe()
    {
        if (!sync.Settings.ShopKeepers)
            return "Shopkeepers: off.";
        var moved = _movedAt.Count;
        return $"Shopkeepers: on ({Map.Shops.Count} shops){(moved > 0 ? $", {moved} moved and not seen at the counter yet" : "")}.";
    }
}
