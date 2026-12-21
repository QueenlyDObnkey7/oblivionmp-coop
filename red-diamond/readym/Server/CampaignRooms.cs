using System.Security.Cryptography;
using System.Text.Json;
namespace RedDiamond.Coop.Server;

internal interface ICampaignWorld<TPlayer,TDimension>
{
    long Now { get; }
    TDimension Main { get; }
    Guid? Account(TPlayer player);
    TDimension Resolve(Guid room);
    void Move(TPlayer player, TDimension target);
    bool Present(TPlayer player, TDimension target);
    string? Area(TPlayer player, TDimension target);
    CampPoint? Standing(TPlayer player, TDimension target);
    void Travel(TPlayer player, TDimension target, CampPoint spot);
}

internal readonly record struct EntryState(bool Ready, string? Problem = null);

internal interface ISeamless<TPlayer,TDimension>
{
    void Begin(TPlayer player, Guid account, Guid room, TDimension dimension);
    EntryState State(TPlayer player);
    void Tick(TPlayer player);
    void Leave(TPlayer player);
    void Disconnect(TPlayer player);
}

internal sealed record Campaign(Guid Id, string Name, int Capacity, DateTimeOffset Updated, string Owner)
{
    public string[] Members { get; init; } = [];
    public string? InviteCode { get; init; }
    public bool Includes(string account) => Owner == account || Members.Contains(account, StringComparer.Ordinal);
}
internal sealed record Request(string? Name, int Capacity, Guid Id, bool Private = false,
    string? Code = null, Guid Ticket = default);

// This coordinator runs on the server thread. Only durable room/account IDs enter storage.
internal sealed class CampaignRooms<TPlayer,TDimension>(string root, ICampaignWorld<TPlayer,TDimension> world,
    ISeamless<TPlayer,TDimension>? single = null)
    where TPlayer : notnull where TDimension : notnull
{
    private sealed class Session(Guid room, TDimension dimension, Guid account)
    {
        public Guid Room { get; } = room;
        public TDimension Dimension { get; } = dimension;
        public Guid Account { get; } = account;
        public Guid Ticket { get; } = Guid.NewGuid();
        public bool Arrived, Leaving, Returned, JournalUnavailable;
        public bool VisitPending = true;
        public string? ReturningTo;
        public bool JoinedAfterTravel;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly PersonalCamp camps = new(root);
    private readonly CampaignJournal journal = new(root);
    private readonly string catalog = Path.Combine(root, "campaigns.json");
    private List<Campaign> rooms = [];
    private readonly Dictionary<TPlayer,Session> active = [];
    private readonly Dictionary<(TPlayer Player, bool Read),long> last = [];
    private readonly Dictionary<TPlayer,Session> departed = [];
    private bool enabled;
    private StoryHosts? hosts;

    public void Load()
    {
        if (!File.Exists(Path.Combine(root, "isolated-test-only"))) return;
        if (File.Exists(catalog))
            rooms = JsonSerializer.Deserialize<List<Campaign>>(File.ReadAllText(catalog), Json)
                ?? throw new InvalidDataException("Invalid campaign catalog.");
        // A legacy v0.2 catalog has no version field. Never bind a private
        // campaign to an ambiguous world ID or make an invalid code public.
        static bool AccountId(string? value) => Guid.TryParseExact(value, "D", out var id) &&
            id != Guid.Empty && value == id.ToString();
        var ids = new HashSet<Guid>();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rooms)
        {
            if (r == null || r.Id == Guid.Empty || !ids.Add(r.Id) || string.IsNullOrWhiteSpace(r.Name) ||
                r.Name.Length > 48 || r.Capacity is <2 or >4 || !AccountId(r.Owner) || r.Members == null ||
                r.Members.Length > 32 || r.Members.Any(m => !AccountId(m)) ||
                r.Members.Contains(r.Owner) || r.Members.Distinct().Count() != r.Members.Length ||
                (r.InviteCode is { } key && (key.Length != 24 || !key.All(Uri.IsHexDigit) || !codes.Add(key))))
                throw new InvalidDataException("Invalid or ambiguous campaign catalog. Original file retained.");
        }
        if (File.Exists(Path.Combine(root,"story-hosts"))) hosts = new(root);
        if (File.Exists(Path.Combine(root,"seamless-worlds")) != (single != null) ||
            (single != null && hosts != null))
            throw new InvalidDataException("Ambiguous campaign host settings.");
        enabled = true;
    }

    private void Save(List<Campaign> snapshot)
    {
        using (var stream = new FileStream(catalog+".tmp",FileMode.Create,FileAccess.Write,FileShare.None))
        {
            JsonSerializer.Serialize(stream,snapshot,Json);
            stream.Flush(flushToDisk:true);
        }
        File.Move(catalog+".tmp",catalog,true);
        rooms = snapshot;
    }

    public void Disconnect(TPlayer player, Guid? expectedAccount = null)
    {
        if (expectedAccount.HasValue && active.TryGetValue(player,out var live) &&
            live.Account != expectedAccount.Value) return;
        single?.Disconnect(player);
        active.Remove(player);
        departed.Remove(player);
        last.Remove((player,true));
        last.Remove((player,false));
    }

    public void Joined(TPlayer player, string? enteredArea = null)
    {
        if (!active.TryGetValue(player, out var s)) return;
        if (s.ReturningTo != null)
            s.JoinedAfterTravel = (enteredArea ?? world.Area(player, s.Dimension)) == s.ReturningTo;
        s.VisitPending = true;
        Observe(player, s);
    }

    // A client can close the overlay during loading. Never rely on its polling to
    // release a seat, and don't do per-frame or per-poll writes to the journal.
    public void Tick()
    {
        if (active.Count == 0) return;
        foreach (var (player, s) in active)
        {
            if (!s.Leaving && single != null && world.Account(player) == s.Account)
                single.Tick(player);
            if (s.Leaving || s.VisitPending) Observe(player, s);
        }
    }

    private static bool StorageError(Exception e) =>
        e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    private void Observe(TPlayer player, Session s)
    {
        if (world.Account(player) != s.Account) return;
        if (s.Leaving)
        {
            if (world.Present(player, world.Main))
            {
                active.Remove(player);
                departed[player] = s;
            }
            return;
        }
        if (single != null && !single.State(player).Ready) return;
        if (!s.VisitPending || world.Area(player, s.Dimension) is not { } area) return;
        if (s.ReturningTo != null)
        {
            if (!s.JoinedAfterTravel || s.ReturningTo != area) return;
            s.ReturningTo = null;
        }
        s.VisitPending = false;
        try { journal.Visit(s.Room, area); s.JournalUnavailable = false; }
        catch (Exception e) when (StorageError(e)) { s.JournalUnavailable = true; }
    }

    private int Occupancy(Campaign room) =>
        hosts?.Online(room.Id, room.Capacity, rooms.IndexOf(room), room.Members.Length)
        ?? active.Values.Count(r => r.Room == room.Id);

    private object Card(Campaign room, string account, Session? session = null) => new {
        room.Id, room.Name, room.Capacity, room.Updated,
        member = room.Includes(account), inviteOnly = room.InviteCode is not null,
        inviteCode = room.Owner == account ? room.InviteCode : null,
        active = Occupancy(room),
        seamless = single != null, arrived = session?.Arrived ?? false,
        ticket = session?.Ticket, leaving = session?.Leaving ?? false
    };

    private (bool,string) Story(Campaign room, string account, bool start)
    {
        if (hosts == null || !room.Includes(account)) return Error("Campaign not found.");
        var response = hosts.Get(room.Id, room.Capacity, rooms.IndexOf(room), room.Members.Length, start);
        if (response?.Error != null) return Error("Room could not start. Check the host console, then resume this save.");
        // The room can fill between a successful join request and the connection poll.
        if (response?.Online >= room.Capacity) return Error("This party is full.");
        return Ok(new {
            room.Id, room.Name, room.Capacity, room.Updated, member=true, inviteOnly = room.InviteCode != null,
            inviteCode = room.Owner == account ? room.InviteCode : null,
            preparing = response == null, connection = response?.Connection, password = response?.Password
        });
    }

    private static (bool, string) Ok(object result) => (true, JsonSerializer.Serialize(result, Json));
    private static (bool, string) Error(string message) => (false, message);

    private (bool, string) Status(TPlayer player, Session s)
    {
        Observe(player, s);
        if (s.Leaving) return Ok(new { ready = false, leaving = true, left = !active.ContainsKey(player) });
        if (s.ReturningTo != null) return Ok(new { ready = false, returning = true });
        if (single != null)
        {
            var state = single.State(player);
            if (!state.Ready) return Ok(new { ready = false, problem = state.Problem });
        }
        if (!world.Present(player, s.Dimension)) return Ok(new { ready = false, leaving = false });

        s.Arrived = true;
        string? camp = null;
        bool campUnavailable = false;
        try
        {
            if (camps.Location(s.Room, s.Account) is { } place)
                camp = CampaignJournal.Label(place) ?? "Saved campsite";
        }
        catch (Exception e) when (StorageError(e)) { campUnavailable = true; }
        string[] recent = [];
        try { recent = journal.Recent(s.Room); }
        catch (Exception e) when (StorageError(e)) { s.JournalUnavailable = true; }
        int present = active.Count(kv => kv.Value.Room == s.Room && !kv.Value.Leaving &&
            (single == null || single.State(kv.Key).Ready) && world.Account(kv.Key) == kv.Value.Account && world.Present(kv.Key, s.Dimension));
        return Ok(new {
            ready = true, leaving = false, present, recent, s.JournalUnavailable,
            camp, campUnavailable, canReturn = camp != null && !s.Returned
        });
    }

    public (bool Ok, string Payload) Handle(TPlayer player, string action, string payload)
    {
        if (!enabled) return Error("Co-op rooms require the dedicated test instance.");
        if (world.Account(player) is not { } accountId || accountId == Guid.Empty)
            return Error("Waiting for the ReadyM account.");
        string account = accountId.ToString();
        if (payload is null || payload.Length > 512) return Error("Invalid request size.");
        bool read = action is "rooms" or "arrival" or "host";
        long now = world.Now;
        if (last.TryGetValue((player,read), out var previous) && now-previous < (read ? 150 : 350))
            return Error("Please wait a moment and try again.");
        last[(player,read)] = now;
        try
        {
            active.TryGetValue(player, out var session);
            if (session != null && session.Account != accountId) return Error("Campaign session expired.");
            if (action == "rooms")
            {
                if (session?.Leaving == true)
                {
                    Observe(player, session);
                    if (!active.ContainsKey(player)) session = null;
                }
                return Ok(new {
                    rooms = rooms.Where(r => r.InviteCode is null || r.Includes(account))
                        .OrderByDescending(r => r.Updated).Select(r => Card(r,account)).ToArray(),
                    seamless = single != null,
                    current = session == null ? null : Card(rooms.Single(r => r.Id == session.Room), account, session)
                });
            }
            var req = JsonSerializer.Deserialize<Request>(payload, Json);
            if (req == null) return Error("Invalid campaign request.");
            if (action is "arrival" or "leave" or "mark" or "return")
            {
                if (session == null && action is ("arrival" or "leave") && departed.TryGetValue(player, out var done) &&
                    done.Ticket == req.Ticket && done.Account == accountId) return Ok(new { left = true });
                if (session == null || session.Ticket != req.Ticket) return Error("Refresh the lobby to check your campaign.");
                if (action == "arrival") return Status(player, session);
                if (session.ReturningTo != null) return Error("Wait until you reach your camp.");
                if (action == "leave")
                {
                    if (!session.Leaving)
                    {
                        if (!world.Present(player, session.Dimension)) return Error("Wait for the campaign to load before leaving.");
                        single?.Leave(player);
                        session.Leaving = true;
                        try { world.Move(player, world.Main); }
                        catch { session.Leaving = false; throw; }
                    }
                    return Status(player, session);
                }
                if (single?.State(player).Ready == false) return Error("Wait until your character is ready.");
                if (session.Leaving || !world.Present(player, session.Dimension) ||
                    world.Standing(player, session.Dimension) is not { } point)
                    return Error("Wait until you are in the campaign, alive and out of combat.");
                if (action == "mark")
                {
                    camps.Mark(session.Room, accountId, point.Area, point.Position, point.Yaw);
                    // Overwriting a bookmark cannot be used to enable another trip.
                    session.Returned = true;
                }
                else
                {
                    if (session.Returned) return Error("Return to camp is available once when resuming.");
                    if (camps.Read(session.Room, accountId) is not { } camp) return Error("You have no camp here yet.");
                    session.Returned = true;
                    session.ReturningTo = camp.Area;
                    // One-shot even if travel throws. Don't re-dispatch an ambiguous event.
                    try { world.Travel(player, session.Dimension, camp); }
                    catch { session.ReturningTo = null; throw; }
                    return Ok(new { travelling = true });
                }
                return Status(player, session);
            }
            if (action == "host")
            {
                var memberRoom = rooms.Find(r => r.Id == req.Id && r.Includes(account));
                if (memberRoom == null || hosts == null || !world.Present(player, world.Main))
                    return Error("Campaign not found.");
                return Story(memberRoom,account,false);
            }
            if (action is not ("create" or "resume" or "invite")) return Error("Unknown lobby action.");
            if (session != null || active.Values.Any(r => r.Account == accountId))
                return Error("Leave the active campaign before switching.");
            if (!world.Present(player, world.Main)) return Error("Waiting for your character in the lobby world.");
            Campaign room;
            if (action == "create")
            {
                string name = req.Name?.Trim() ?? "";
                if (name.Length is <1 or >48 || name.Any(c => char.IsControl(c) ||
                    char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) || req.Capacity is <2 or >4)
                    return Error("Choose a valid name and party size.");
                if (rooms.Count >= 24 || rooms.Count(r => r.Owner == account) >= 4)
                    return Error("Campaign limit reached.");
                room = new(Guid.NewGuid(),name,req.Capacity,DateTimeOffset.UtcNow,account) {
                    InviteCode = req.Private ? Convert.ToHexString(RandomNumberGenerator.GetBytes(12)) : null
                };
                Save([..rooms,room]);
            }
            else
            {
                var code = req.Code?.Trim();
                var saved = action == "invite"
                    ? (code is { Length:24 } ? rooms.Find(r => r.InviteCode is { } key &&
                        string.Equals(key,code,StringComparison.OrdinalIgnoreCase)) : null)
                    : rooms.Find(r => r.Id == req.Id && (r.InviteCode is null || r.Includes(account)));
                if (saved == null) return Error(action == "invite" ? "Invite code not found." : "Campaign not found.");
                if (Occupancy(saved) >= saved.Capacity) return Error("This party is full.");
                bool member = saved.Includes(account);
                if (!member && saved.Members.Length >= 32) return Error("This campaign has reached its member limit.");
                room = saved with {
                    Updated = DateTimeOffset.UtcNow,
                    Members = member ? saved.Members : [..saved.Members,account]
                };
                Save(rooms.Select(r => r.Id == room.Id ? room : r).ToList());
            }
            if (hosts != null) return Story(room,account,true);
            var dimension = world.Resolve(room.Id);
            if (EqualityComparer<TDimension>.Default.Equals(dimension, world.Main) ||
                active.Values.Any(s => s.Room != room.Id && EqualityComparer<TDimension>.Default.Equals(s.Dimension, dimension)))
                return Error("The campaign could not obtain a separate world.");
            departed.Remove(player);
            active[player] = new(room.Id, dimension, accountId);
            try
            {
                single?.Begin(player, accountId, room.Id, dimension);
                world.Move(player, dimension);
            }
            catch { single?.Disconnect(player); active.Remove(player); throw; }
            return Ok(Card(room, account, active[player]));
        }
        catch (JsonException) { return Error("Invalid campaign request."); }
        catch (Exception e) when (StorageError(e)) { return Error("Campaign storage is unavailable."); }
        catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or ArgumentException)
        { return Error("Travel unavailable. Reopen the lobby to check your campaign."); }
    }
}
