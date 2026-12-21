using Microsoft.Extensions.Logging;
using OblivionMP.SDK.Common;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Serverside.Items;
using OblivionMP.SDK.Serverside.World;
using ReadyM.Api.Idents;
using System.Numerics;

namespace RedDiamond.Coop.Server;

// Every call runs on the game thread. Never retain a body handle across a load.
internal sealed class RoomTravel : ISeamless<PlayerId,DimensionId>, IDisposable
{
    private enum Phase { Loading, Verify, Prepare, Creator, Playing, Returning, Failed }
    private sealed class Visit(Guid room, Guid account, DimensionId dimension,
        RoomProfiles.Profile target, long started)
    {
        internal readonly Guid Room = room, Account = account;
        internal readonly DimensionId Dimension = dimension;
        internal readonly string Nonce = Guid.NewGuid().ToString("N");
        internal readonly RoomProfiles.Profile Target = target;
        internal bool Fresh => Target.Room == Guid.Empty;
        internal Phase Phase;
        internal bool Closed;
        internal long Since = started, NextCapture, NextCommit;
        internal RoomProfiles.Profile? Pending;
        internal string? Problem;
    }

    private readonly Dictionary<PlayerId,Visit> sessions = [];
    private readonly Dictionary<PlayerId,Guid> inLobby = [];
    private readonly HashSet<Guid> previous = [];
    private readonly CampaignService.World world;
    private readonly SpawnPoints spawns;
    private readonly RoomIntroRpc intro;
    private readonly ILogger logger;
    private readonly RoomQuests quests;
    private readonly RoomProfiles profiles;

    internal RoomTravel(string root, CampaignService.World world, SpawnPoints spawns, Inventories inventories,
        RoomIntroRpc intro, ILogger logger)
    {
        this.world=world;
        this.spawns=spawns;
        this.intro=intro;
        this.logger=logger;
        quests = new(root,inventories);
        profiles = new(root);
        string folder = Path.GetFullPath(Path.Combine("saves","players"));
        if (Directory.Exists(folder))
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                string name=Path.GetFileName(file).Split('.')[0];
                if (name.StartsWith("player_",StringComparison.OrdinalIgnoreCase)) name=name[7..];
                if (Guid.TryParse(name,out var id)) previous.Add(id);
            }
        intro.Finished += Finished;
        logger.LogInformation("[Co-op] Single-process campaign worlds enabled. Character and quest saves scoped by room.");
    }

    private RoomProfiles.Profile Origin(Guid account, MainCharacter body) =>
        profiles.Origin(account, () => RoomCharacter.Capture(body, RoomQuests.Filter(body)),previous.Contains(account));

    internal void Joined(PlayerId player)
    {
        // Collect a pristine starting body before an account can travel.
        if (!sessions.ContainsKey(player) && world.Account(player) is { } id && id != Guid.Empty &&
            world.Located(player,world.Main,out var first,out _) && first.Hp>0 && first.Race.Value != 0)
        {
            try { NormalizeLobby(player,id,first); }
            catch (Exception e) { logger.LogWarning(e,"[Co-op] Could not read the starting character."); }
        }
    }

    private void NormalizeLobby(PlayerId player, Guid id, MainCharacter body)
    {
        if (inLobby.GetValueOrDefault(player)==id) return;
        var origin = Origin(id,body);
        // The engine restores one account-wide player on reconnect. Remove the
        // previous campaign's projection before offering a room choice.
        var reserved = RoomQuests.Filter(body);
        if (RoomCharacter.Capture(body,reserved)!=origin.Actor)
            RoomCharacter.Restore(body,origin.Actor,reserved);
        Spawn(body,null);
        quests.ResetForTransfer(body);
        inLobby[player]=id;
    }

    private void Spawn(MainCharacter body,RoomProfiles.Position? point)
    {
        SpawnPoint? spawn = null;
        if (point is { } p)
        {
            var area = new AreaId(p.Area);
            if (area == AreaId.Invalid) throw new InvalidDataException("Unrecognized saved area.");
            spawn = new SpawnPoint(area,new Vector3(p.X,p.Y,p.Z),p.Yaw);
        }
        spawns.Set(body,spawn);
    }

    public void Begin(PlayerId player, Guid account, Guid room, DimensionId dimension)
    {
        if (sessions.ContainsKey(player) || world.Account(player) != account ||
            !world.Located(player,world.Main,out var body,out _) || body.IsDead || body.Hp<=0 || body.Race.Value==0)
            throw new InvalidOperationException("No lobby body.");
        NormalizeLobby(player,account,body);
        var seed = Origin(account,body);
        var target = profiles.Find(room,account) ?? seed;
        bool escaped = quests.HasEscaped(room,account);
        if (escaped && target.Room == Guid.Empty)
            throw new InvalidDataException("No matching character for the saved quest progress.");

        // Set the destination before the dimension load. A fresh visit must use the
        // real prison seed. Interrupted introductions use the ESP's checkpoint path.
        var snapshot = new Visit(room,account,dimension,target,world.Now);
        // Never materialize the destination inventory in the shared lobby.
        quests.ResetForTransfer(body);
        sessions.Add(player,snapshot);
        inLobby.Remove(player);
        Spawn(body,escaped ? target.Place : null);
    }

    public EntryState State(PlayerId player)
    {
        if (!sessions.TryGetValue(player,out var visit)) return new(false,"No active transfer. Return to the lobby.");
        return new(visit.Problem==null && (visit.Phase is Phase.Creator or Phase.Playing),visit.Problem);
    }

    private bool Here(PlayerId player, Visit v, out MainCharacter body, out string area)
    {
        body=default;
        area="";
        if (world.Account(player)!=v.Account || !world.Located(player,v.Dimension,out body,out var actual)) return false;
        area=actual.Area.ToManaged();
        return true;
    }

    private void Finished(PlayerId player,string nonce)
    {
        if (sessions.TryGetValue(player,out var v) && v.Phase==Phase.Creator && v.Nonce==nonce &&
            world.Account(player)==v.Account) v.Closed=true; // Commit only once Here() confirms arrival.
    }

    private static bool Cell(string actual, string code, string name) =>
        string.Equals(actual,"L_PersistentDungeon-"+code,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(actual,name,StringComparison.OrdinalIgnoreCase);

    public void Tick(PlayerId player)
    {
        if (!sessions.TryGetValue(player,out var v) || v.Phase is Phase.Returning or Phase.Failed) return;
        try
        {
            long now = world.Now;
            if (v.Phase is Phase.Loading or Phase.Verify or Phase.Prepare && now-v.Since > 45000)
                v.Problem = "Still waiting for the world or quest plug-in. Check again or return to the lobby.";
            if (!Here(player,v,out var body,out var area) || body.IsDead || body.Hp<=0) return;
            switch(v.Phase)
            {
                case Phase.Loading:
                    // Spawn points are per account. Clear the temporary destination
                    // once loaded so the next login cannot spawn there in Main.
                    Spawn(body,null);
                    RoomCharacter.Restore(body,v.Target.Actor,RoomQuests.Filter(body));
                    v.Phase=Phase.Verify;
                    return;
                case Phase.Verify:
                    if (!RoomCharacter.Matches(body,v.Target.Actor,RoomQuests.Filter(body)))
                        throw new InvalidDataException("The destination character did not stay applied.");
                    quests.Enter(v.Room,v.Account,body);
                    v.Phase=Phase.Prepare;
                    goto case Phase.Prepare;
                case Phase.Prepare:
                    if (!quests.Prepare(v.Room,v.Account,body,v.Fresh)) return;
                    bool checkpoint = quests.NeedsCheckpoint(v.Room,v.Account);
                    if (checkpoint && !Cell(area,"272F2","ImperialSewers03")) return;
                    if (v.Fresh && !checkpoint && !Cell(area,"1FBB9","ImperialDungeon01")) return;
                    v.Problem=null;
                    if (v.Fresh)
                    {
                        v.Phase=Phase.Creator;
                        v.Since=now;
                        intro.Begin(player,v.Nonce,!checkpoint);
                        return;
                    }
                    v.Phase=Phase.Playing;
                    goto case Phase.Playing;
                case Phase.Creator:
                    if (!v.Closed)
                    {
                        if (now-v.Since>300000)
                            v.Problem="Character creation is still pending. Finish the menu or return to the lobby.";
                        return;
                    }
                    v.Problem=null;
                    v.Phase=Phase.Playing;
                    goto case Phase.Playing;
                case Phase.Playing:
                    if (v.Problem!=null && now<v.NextCapture) return;
                    quests.Tick(v.Room,v.Account,body);
                    if (now>=v.NextCapture)
                    {
                        Capture(v,body,area);
                        v.NextCapture=now+1500;
                    }
                    if (now>=v.NextCommit)
                    {
                        Commit(v);
                        v.Problem=null;
                        v.NextCommit=now+12000;
                    }
                    return;
            }
        }
        catch (Exception e)
        {
            if (v.Phase==Phase.Playing)
            {
                // A temporary unsupported item or an I/O fault must never turn
                // a live visit into a failed admission that skips the final save.
                if (v.Problem==null) logger.LogError(e,"[Co-op] Could not save live room {Room}.",v.Room);
                v.Problem="The latest room save failed. Check your items and server log before switching.";
                v.NextCommit=world.Now+5000;
                v.NextCapture=v.NextCommit;
                return;
            }
            logger.LogError(e,"[Co-op] Room {Room} stopped at {Phase}. Preserving the last good profile.",v.Room,v.Phase);
            v.Problem="Your character or quest data could not be confirmed. Return to the lobby and check the server log.";
            v.Phase=Phase.Failed;
        }
    }

    private static void Capture(Visit v,MainCharacter body,string area)
    {
        if (body.IsDead || body.Hp<=0 || body.Race.Value==0) return;
        var p=body.Position;
        v.Pending = new(v.Room,v.Account,RoomCharacter.Capture(body,RoomQuests.Filter(body)),
            new(area,p.X,p.Y,p.Z,body.Rotation));
    }

    private void Commit(Visit v)
    {
        if (v.Pending is not { } row) return;
        profiles.Save(row);
        v.Pending=null;
    }

    public void Leave(PlayerId player)
    {
        if (!sessions.TryGetValue(player,out var v)) return; // Retry a failed SDK move.
        if (!Here(player,v,out var body,out var area)) throw new InvalidOperationException();
        if (v.Phase==Phase.Playing)
        {
            if (body.InCombat || body.IsDead || body.Hp<=0) throw new InvalidOperationException("Cannot switch now.");
            quests.Tick(v.Room,v.Account,body);
            Capture(v,body,area);
        }
        Commit(v);
        if (v.Phase==Phase.Creator) intro.Cancel(player,v.Nonce);
        v.Phase=Phase.Returning;
        quests.Exit(v.Room,v.Account);
        var seed = Origin(v.Account,body);
        RoomCharacter.Restore(body,seed.Actor,RoomQuests.Filter(body));
        quests.ResetForTransfer(body);
        Spawn(body,null);
        sessions.Remove(player);
    }

    public void Disconnect(PlayerId player)
    {
        inLobby.Remove(player);
        if (!sessions.Remove(player,out var v)) return;
        try
        {
            if (v.Phase==Phase.Loading && world.Account(player)==v.Account &&
                world.Located(player,world.Main,out var lobbyBody,out _)) Spawn(lobbyBody,null);
            if (v.Phase==Phase.Playing && Here(player,v,out var body,out var area))
            {
                quests.Tick(v.Room,v.Account,body);
                Capture(v,body,area);
            }
        }
        catch (Exception e) { logger.LogWarning(e,"[Co-op] Final body unavailable. Using last snapshot."); }
        try { Commit(v); }
        catch (Exception e) { logger.LogError(e,"[Co-op] Unable to save disconnected character."); }
        quests.Exit(v.Room,v.Account);
    }

    public void Dispose()
    {
        intro.Finished -= Finished;
        foreach (var player in sessions.Keys.ToArray()) Disconnect(player);
    }
}
