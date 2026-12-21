using System.Text.Json;
using CoopQuestSync.Server;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Common.Archetypes.Mixins;
using OblivionMP.SDK.Serverside.Items;
using ReadyM.Api.Idents;
using ReadyM.Relay.Common.Oblivion;
using ReadyM.Relay.Common.Oblivion.ECS.Values;
using ReadyM.Relay.Common.Oblivion.Rpc;

namespace RedDiamond.Coop.Server;

// The coordinator supplies only bodies confirmed in their assigned campaign area.
// No world query or event broadcast. Local form IDs survive different plugin slots.
internal sealed class RoomQuests(string root, Inventories inventories)
{
    private const uint Amulet = 0x000250A0;
    private const uint Mask = 0x00FFFFFF;
    // This installation has 13 masters and exactly one ESP. Never remove items from
    // Oblivion.esm or a DLC, even if a local ID coincides with one of our controls.
    private const uint ExpectedSlot = 0x0D000000;
    internal Func<long> Now { get; init; } = static () => Environment.TickCount64;
    private static readonly TokenMap Map = TokenMap.LoadEmbedded();
    private static readonly uint ExitToken = Token("MQ01", 88);
    private static readonly uint DeliveredToken = Token("MQ02", 50);
    private static uint Token(string quest, int stage) => Map.TryGetToken(new(quest,stage),out var local)
        ? local : throw new InvalidDataException("Missing campaign quest marker.");

    internal static bool IsQuestItem(uint formId)
    {
        if ((formId & ~Mask) != ExpectedSlot) return false;
        uint id = formId & Mask;
        return id == Map.BeaconLocalId || id == Map.SeqLocalId || id == Map.AckLocalId ||
            id == Map.BusyLocalId || id == Map.FreezeLocalId || id == Map.IntroLocalId ||
            id == Map.StartOfferLocalId || id == Map.StartPrisonLocalId || id == Map.StartDoneLocalId ||
            id == Map.StartKitLocalId || Map.AllowLocalIds.Values.Contains(id) ||
            Map.TryGetStage(id,out _) || Map.Gates.ContainsKey(id) || Map.Deaths.ContainsKey(id) ||
            (id >= Map.Legacy.Start && id < Map.Legacy.End);
    }

    private static uint BeaconSlot(MainCharacter body)
    {
        for (int i=0;i<body.ItemsCount;i++)
        {
            var item = body.GetItems(i);
            uint form = item.FormId.FormId;
            uint slot = form & ~Mask;
            if (item.Count <= 0 || (form & Mask) != Map.BeaconLocalId ||
                slot < ExpectedSlot || slot == 0xFF000000) continue;
            if (slot != ExpectedSlot)
                throw new InvalidDataException("Unexpected co-op quest ESP slot. Check the campaign load order.");
        }
        return ExpectedSlot; // The lobby can restore a profile before the beacon appears.
    }

    internal static Func<uint,bool> Filter(MainCharacter body)
    {
        uint slot = BeaconSlot(body);
        return form => (form & ~Mask) == slot && IsQuestItem(form);
    }

    // Clear CQSIntro too. CQSNewStart recomputes it every 0.5s in GameMode
    // from Charactergen/MQ01. The old body's count cannot indicate arrival.
    internal void ResetForTransfer(MainCharacter body)
    {
        var include = Filter(body);
        var remove = new Dictionary<uint,int>();
        for (int i=0;i<body.ItemsCount;i++)
        {
            var item = body.GetItems(i);
            uint form = item.FormId.FormId;
            if (item.Count > 0 && include(form) && (form & Mask) != Map.BeaconLocalId)
                remove[form] = checked(remove.GetValueOrDefault(form)+item.Count);
        }
        foreach (var (form,count) in remove)
            if (!Remove(body,form,count))
                throw new InvalidOperationException("Could not clear prior campaign quest controls.");
    }

    private sealed record Journal(Guid Room, HashSet<uint> Shared, Dictionary<Guid,HashSet<uint>> Personal);
    private readonly Dictionary<Guid,Journal> books = [];
    private string PathFor(Guid room) => Path.Combine(root,"room-quests",room.ToString("N")+".json");
    private static bool SharedStage(uint local) => Map.TryGetStage(local,out var stage) && Map.IsShared(stage.Quest);

    private Journal Book(Guid room)
    {
        if (room == Guid.Empty) throw new InvalidDataException("Missing campaign.");
        if (books.TryGetValue(room,out var book)) return book;
        string path = PathFor(room);
        if (File.Exists(path))
        {
            book = JsonSerializer.Deserialize<Journal>(File.ReadAllText(path),JsonSerializerOptions.Web);
            if (book == null || book.Room != room || book.Shared == null || book.Personal == null ||
                book.Shared.Any(id => !SharedStage(id)) || book.Personal.Count > 33 ||
                book.Personal.Any(pair => pair.Key == Guid.Empty || pair.Value == null ||
                    pair.Value.Any(id => !Map.TryGetStage(id,out _))))
                throw new InvalidDataException("Invalid campaign quest journal.");
        }
        else book = new(room,[],[]);
        return books[room] = book;
    }

    internal bool Escaped(Guid room) => Book(room).Personal.Values.Any(p => p.Contains(ExitToken));
    internal bool HasEscaped(Guid room, Guid account) =>
        Book(room).Personal.TryGetValue(account,out var stages) && stages.Contains(ExitToken);

    private enum Phase { Admission, Tutorial, Handshake, Restore, Live, Batch }

    private sealed class Visit(Guid room,PlayerId player)
    {
        internal readonly Guid Room = room;
        internal readonly PlayerId Player = player;
        internal Phase Phase;
        internal uint Slot;
        internal bool Requested, Checkpoint, SawBusy;
        internal long Deadline, PrisonSince = -1;
        internal int InitialAck;
        internal long Next;
        // Only progress first witnessed live during this visit can trigger player effects.
        internal readonly HashSet<uint> Live = [];
        internal readonly HashSet<uint> Ignored = [];
    }

    private readonly Dictionary<Guid,Visit> visits = [];
    internal bool NeedsCheckpoint(Guid room, Guid account) =>
        visits.TryGetValue(account,out var visit) && visit.Room == room && visit.Checkpoint;

    internal void Enter(Guid room, Guid account, MainCharacter body)
    {
        if (account == Guid.Empty) throw new InvalidDataException("Missing campaign account.");
        _ = Book(room);
        if (visits.TryGetValue(account,out var previous))
        {
            if (previous.Room == room && previous.Player == body.PlayerId) return;
            throw new InvalidOperationException("Another campaign still owns this account.");
        }
        visits.Add(account,new(room,body.PlayerId) { Deadline = Now() + 45000 });
    }

    internal void Exit(Guid room, Guid account)
    {
        if (visits.TryGetValue(account,out var visit) && visit.Room == room) visits.Remove(account);
    }

    private sealed class Snapshot
    {
        internal uint Slot;
        internal bool AmuletHeld;
        internal readonly Dictionary<uint,int> Counts = [];
        internal int Count(uint local) => Counts.GetValueOrDefault(local);
    }

    private static Snapshot? Read(Visit visit, MainCharacter body)
    {
        if (body.PlayerId != visit.Player) return null;
        var snapshot = new Snapshot();
        for (int i=0;i<body.ItemsCount;i++)
        {
            var item = body.GetItems(i);
            uint form = item.FormId.FormId;
            if (item.Count <= 0) continue;
            if (form == Amulet) snapshot.AmuletHeld = true;
            if ((form & Mask) != Map.BeaconLocalId || (form & ~Mask) < ExpectedSlot || (form >> 24) == 255) continue;
            uint slot = form & ~Mask;
            if (slot != ExpectedSlot) throw new InvalidDataException("Unexpected campaign quest beacon.");
            snapshot.Slot = slot;
        }
        if (snapshot.Slot == 0 || (visit.Slot != 0 && visit.Slot != snapshot.Slot)) return null;
        visit.Slot = snapshot.Slot;
        for (int i=0;i<body.ItemsCount;i++)
        {
            var item = body.GetItems(i);
            uint form = item.FormId.FormId;
            if (item.Count > 0 && (form & ~Mask) == snapshot.Slot)
                snapshot.Counts[form & Mask] = checked(snapshot.Count(form & Mask)+item.Count);
        }
        return snapshot;
    }

    private void Add(MainCharacter body, uint form, int count = 1) =>
        inventories.Add(body.As<Equipment>(),new InventoryEntry(new FormId(form),count,0));

    private bool Remove(MainCharacter body, uint form, int count)
    {
        var stack = new ItemStackData { BaseId = new FormId(form), Count = count,
            Durability = InventoryEntry.NoInstanceOverride, Charge = InventoryEntry.NoInstanceOverride };
        return inventories.TryTake(body.As<Equipment>(),stack);
    }

    // Never wake the ESP on the tick that removed a stale replay switch.
    private bool Switches(MainCharacter body, Snapshot seen, bool live)
    {
        bool settled = true;
        foreach (var (category,id) in Map.AllowLocalIds)
        {
            int count = seen.Count(id);
            if (category == "ranks" || live)
            {
                if (count == 0) { Add(body,seen.Slot | id); settled = false; }
            }
            else if (count > 0) { Remove(body,seen.Slot | id,count); settled = false; }
        }
        return settled;
    }

    internal bool Prepare(Guid room, Guid account, MainCharacter body, bool fresh)
    {
        if (!visits.TryGetValue(account,out var v) || v.Room != room || body.PlayerId != v.Player) return false;
        long now = Now();
        // Called only during the coordinator's Prepare phase, including while it
        // waits for the checkpoint cell. Never leave CEF covering a stuck prompt.
        if (now >= v.Deadline)
            throw new InvalidOperationException("The prison start or quest plug-in did not confirm arrival.");
        if (body.IsDead || Read(v,body) is not { } seen) return false;
        if (v.Phase != Phase.Admission) return true;
        var book = Book(room);
        var own = book.Personal.GetValueOrDefault(account);
        bool escaped = own?.Contains(ExitToken) == true;
        if (!v.Requested)
        {
            v.Checkpoint = !escaped && (!fresh || Escaped(room));
            bool cleared = true;
            foreach (var (id,count) in seen.Counts)
            {
                // A newly admitted body may still carry a previous visit's server controls.
                bool stage = Map.TryGetStage(id,out _);
                if (stage && own?.Contains(id) != true && SharedStage(id)) v.Ignored.Add(id);
                if (!(stage && own?.Contains(id) != true) && id != Map.StartPrisonLocalId &&
                    id != Map.StartOfferLocalId && id != Map.StartDoneLocalId && id != Map.StartKitLocalId &&
                    id != Map.BusyLocalId && id != Map.FreezeLocalId && !Map.Gates.ContainsKey(id) &&
                    !Map.Deaths.ContainsKey(id)) continue;
                Remove(body,seen.Slot | id,count);
                cleared = false;
            }
            if (!Switches(body,seen,false) || !cleared)
            {
                v.PrisonSince = -1;
                return false;
            }
        }
        int intro = seen.Count(Map.IntroLocalId);
        if (escaped)
        {
            // This personal marker tells the start script to stop Charactergen on rejoin.
            if (seen.Count(ExitToken) == 0) { Add(body,seen.Slot | ExitToken); return false; }
            if (intro != 0) return false;
        }
        else if (!v.Requested)
        {
            // A count of 2 means no active prison intro. CQSStartOffer at either
            // count opens a native MessageBox underneath the lobby and is unsafe.
            // Even 1 can be the transient first increment on the way to 2.
            if (intro != 1) { v.PrisonSince = -1; return false; }
            if (v.PrisonSince < 0) v.PrisonSince = now;
            if (now - v.PrisonSince < 800) return false;
            if (v.Checkpoint)
            {
                // Only the automatic ESP checkpoint branch is allowed under CEF.
                Add(body,seen.Slot | Map.StartPrisonLocalId);
                v.Requested = true;
                return false;
            }
        }
        else
        {
            if (seen.Count(Map.StartDoneLocalId) == 0) return false;
            if (!book.Shared.Contains(DeliveredToken) && !seen.AmuletHeld) Add(body,Amulet);
        }
        v.Phase = Phase.Tutorial;
        return true;
    }

    // Persist a complete replacement before making the new progress visible to another visit.
    private Journal Observe(Guid account, Visit v, Snapshot seen, bool publish, bool live)
    {
        var old = Book(v.Room);
        var prior = old.Personal.GetValueOrDefault(account);
        HashSet<uint>? own = null;
        HashSet<uint>? shared = null;
        foreach (var id in seen.Counts.Keys)
        {
            // Only the sewer-exit marker survives as a private tutorial fact.
            if (id != ExitToken && (!SharedStage(id) || v.Ignored.Contains(id))) continue;
            if (prior?.Contains(id) != true) (own ??= prior == null ? [] : [..prior]).Add(id);
            if (publish && SharedStage(id) && !old.Shared.Contains(id))
                (shared ??= [..old.Shared]).Add(id);
        }
        if (own == null && shared == null) return old;
        var next = new Journal(old.Room,shared ?? old.Shared,new(old.Personal));
        if (own != null) next.Personal[account] = own;
        StoryHosts.Write(PathFor(v.Room),next);
        books[v.Room] = next;
        if (shared != null && live)
        {
            foreach (var (other,session) in visits)
            {
                if (other == account || session.Room != v.Room ||
                    session.Phase is not (Phase.Live or Phase.Batch)) continue;
                foreach (var id in shared)
                    if (!old.Shared.Contains(id)) session.Live.Add(id);
            }
        }
        return next;
    }

    internal void Tick(Guid room, Guid account, MainCharacter body)
    {
        if (!visits.TryGetValue(account,out var v) || v.Room != room || v.Phase == Phase.Admission ||
            body.IsDead || Read(v,body) is not { } seen) return;
        long now = Now();
        bool busy = seen.Count(Map.BusyLocalId) != 0;
        bool outOfSewers = seen.Count(ExitToken) > 0 && seen.Count(Map.IntroLocalId) == 0;
        // MQ01 is private. Even if its marker arrived, do not inject MQ02 stages
        // while the start script still owns this character.
        if (!outOfSewers) return;
        var book = Observe(account,v,seen,false,false);
        if (v.Phase == Phase.Tutorial)
        {
            if (busy || !Switches(body,seen,false)) return;
            // Restore both saved and shared stages with all non-idempotent effects suppressed.
            foreach (var id in book.Personal[account].Union(book.Shared))
                if (seen.Count(id) == 0 && SharedStage(id)) Add(body,seen.Slot | id);
            v.InitialAck = seen.Count(Map.AckLocalId);
            v.Phase = Phase.Handshake;
        }
        if (v.Phase == Phase.Handshake)
        {
            if (!Switches(body,seen,false)) return;
            if (seen.Count(Map.AckLocalId) <= v.InitialAck)
            {
                if (now >= v.Next && !busy)
                {
                    Add(body,seen.Slot | Map.SeqLocalId);
                    v.Next = now + 3000;
                }
                return;
            }
            v.Phase = Phase.Restore;
            v.Next = now + 8000;
        }
        if (v.Phase is Phase.Restore or Phase.Batch)
        {
            if (busy) { v.SawBusy = true; return; }
            if (!v.SawBusy && now < v.Next) return;
            v.SawBusy = false;
            // A settled restore can publish stages genuinely completed during the intro,
            // but it cannot award those stages to other players as live events.
            book = Observe(account,v,seen,true,false);
            v.Phase = Phase.Live;
        }
        if (busy) return;
        book = Observe(account,v,seen,true,true);
        if (body.InDialogue || body.InCombat) return;
        var own = book.Personal[account];
        v.Live.RemoveWhere(id => seen.Count(id) != 0);
        var missing = book.Shared.Where(id => seen.Count(id) == 0).ToList();
        // Never mix an old reward with a current one in the same ESP scan.
        bool live = missing.Count > 0 && missing.All(id => v.Live.Contains(id) && !own.Contains(id));
        if (!Switches(body,seen,live) || missing.Count == 0) return;
        foreach (var id in missing)
        {
            if (live || !v.Live.Contains(id) || own.Contains(id))
            {
                v.Live.Remove(id);
                Add(body,seen.Slot | id);
            }
        }
        Add(body,seen.Slot | Map.SeqLocalId);
        v.Phase = Phase.Batch;
        v.Next = now + 10000;
    }
}
