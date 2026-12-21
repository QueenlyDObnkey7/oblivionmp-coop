using System.Numerics;
using System.Text.Json;
using RedDiamond.Coop.Server;

const int Host = 1, Guest = 2, Visitor = 3;

Run("opt-in, account and main world required", t =>
{
    t.Reject(Host, "create", t.NewRoom);
    t.Enable();
    t.World.Accounts.Remove(Host);
    t.Reject(Host, "create", t.NewRoom);
    t.World.Accounts[Host] = Guid.NewGuid();
    t.World.Actual[Host] = null;
    t.Reject(Host, "create", t.NewRoom);
    t.World.Actual[Host] = 77;
    t.Reject(Host, "create", t.NewRoom);
    t.World.Actual[Host] = t.World.Main;
    t.Reject(Host, "create", new { name = "", capacity = 2 });
    t.Reject(Host, "create", new { name = "Cyrodiil", capacity = 5 });
    Check(t.Call(Host, "rooms").GetProperty("rooms").GetArrayLength() == 0, "Invalid room persisted");
    Check(t.World.Moves == 0, "Rejected player moved");
}, enabled: false);

Run("failed storage leaves catalogue and player untouched", t =>
{
    t.BlockCatalogWrite();
    t.Reject(Host, "create", t.NewRoom);
    Check(t.Call(Host, "rooms").GetProperty("rooms").GetArrayLength() == 0, "Uncommitted room exposed");
    Check(t.World.Moves == 0, "Player moved without a durable room");
});

Run("assignment is not arrival and stale tickets cannot switch worlds", t =>
{
    var room = t.Call(Host, "create", t.NewRoom);
    var ticket = room.GetProperty("ticket").GetGuid();
    Check(t.Call(Host, "rooms").GetProperty("current").GetProperty("ticket").GetGuid() == ticket,
        "Reloaded lobby lost the pending transfer");
    t.Reject(Host, "leave", new { ticket = Guid.NewGuid() });
    t.Reject(Guest, "leave", new { ticket });
    t.Reject(Host, "create", t.NewRoom);
    t.World.Areas[Host] = "L_AnvilWorld";
    foreach (int? area in new int?[] { t.World.Main, null, 77 })
    {
        t.World.Actual[Host] = area;
        t.Engine.Joined(Host);
        var pending = t.Call(Host, "arrival", new { ticket });
        Check(!pending.GetProperty("ready").GetBoolean(), "Wrong or absent area was accepted");
        t.Reject(Host, "mark", new { ticket });
    }
    Check(t.World.Moves == 1, "A poll or stale request triggered another move");
    t.World.Areas[Host] = "L_Tamriel";
    var entered = t.Arrive(Host, ticket);
    Check(!entered.GetProperty("recent").EnumerateArray().Any(x => x.GetString() == "Anvil"),
        "Unverified visit recorded");
    t.Engine.Disconnect(Host);
    t.World.InLobby(Host);
    var newTicket = t.Call(Host, "resume", new { id = room.GetProperty("id") }).GetProperty("ticket").GetGuid();
    Check(newTicket != ticket, "Transfer ticket reused on reconnect");
    t.Reject(Host, "leave", new { ticket });
    t.Arrive(Host, newTicket);
    t.World.Accounts[Host] = Guid.NewGuid();
    t.Reject(Host, "mark", new { ticket = newTicket });
    t.Reject(Host, "return", new { ticket = newTicket });
});

Run("keep party seats until the lobby is actually reached", t =>
{
    var room = t.Call(Host, "create", t.NewRoom);
    var id = room.GetProperty("id");
    var ticket = room.GetProperty("ticket").GetGuid();
    t.Call(Guest, "resume", new { id });
    t.Reject(Visitor, "resume", new { id });
    var live = t.Arrive(Host, ticket);
    Check(live.GetProperty("present").GetInt32() == 1, "Pending seat counted as present");
    var leaving = t.Call(Host, "leave", new { ticket });
    Check(leaving.GetProperty("leaving").GetBoolean(), "World return completed prematurely");
    t.Reject(Host, "mark", new { ticket });
    t.World.Actual[Host] = null;
    t.Engine.Tick();
    var outbound = t.Call(Host, "arrival", new { ticket });
    Check(outbound.GetProperty("leaving").GetBoolean() && !outbound.GetProperty("left").GetBoolean(),
        "Unloaded lobby accepted as destination");
    t.Reject(Visitor, "resume", new { id });
    t.Reject(Host, "create", t.NewRoom);
    t.World.InLobby(Host);
    t.Engine.Tick();
    t.Call(Visitor, "resume", new { id }); // The seat frees even if the departing client never polls.
    Check(t.Call(Host, "arrival", new { ticket }).GetProperty("left").GetBoolean(), "Return unconfirmed");
    Check(t.Call(Host, "leave", new { ticket }).GetProperty("left").GetBoolean(), "Late leave was lost");
    Check(t.World.Moves == 4, "Late leave requested a second load");
    t.Reject(Host, "resume", new { id });
    t.Engine.Disconnect(Guest);
    t.Call(Host, "resume", new { id });
});

Run("refresh racing with departure preserves the ticket receipt", t =>
{
    var ticket = t.Call(Host, "create", t.NewRoom).GetProperty("ticket").GetGuid();
    t.Arrive(Host, ticket);
    t.Call(Host, "leave", new { ticket });
    t.World.InLobby(Host);
    Check(t.Call(Host, "rooms").GetProperty("current").ValueKind == JsonValueKind.Null, "Old room resurfaced");
    Check(t.Call(Host, "arrival", new { ticket }).GetProperty("left").GetBoolean(), "Return receipt lost");
});

Run("campaigns cannot share main or another active dimension", t =>
{
    t.Call(Host, "create", t.NewRoom);
    t.World.OverrideDimension = t.World.Main;
    t.Reject(Guest, "create", t.NewRoom);
    t.World.OverrideDimension = t.World.Target[Host];
    t.Reject(Guest, "create", t.NewRoom);
    Check(t.World.Moves == 1, "Shared dimension accepted");
});

Run("private invitations, party journal and guest resume after restart", t =>
{
    var room = t.Call(Host, "create", new { name = "The Company", capacity = 2, @private = true });
    var id = room.GetProperty("id");
    var code = room.GetProperty("inviteCode").GetString()!;
    t.Arrive(Host, room.GetProperty("ticket").GetGuid());
    Check(t.Call(Guest, "rooms").GetProperty("rooms").GetArrayLength() == 0, "Private room leaked");
    t.Reject(Guest, "resume", new { id });
    t.Reject(Guest, "invite", new { code = "bad" });
    var guest = t.Call(Guest, "invite", new { code = code.ToLowerInvariant() });
    Check(guest.GetProperty("inviteCode").ValueKind == JsonValueKind.Null, "Non-owner received the code");
    t.Arrive(Guest, guest.GetProperty("ticket").GetGuid());
    t.World.Areas[Host] = "L_AnvilWorld";
    t.Engine.Joined(Host);
    t.World.InLobby(Guest);
    t.Restart();
    var saved = t.Call(Guest, "rooms").GetProperty("rooms")[0];
    Check(saved.GetProperty("active").GetInt32() == 0, "Seats still occupied after restart");
    var rejoined = t.Call(Guest, "resume", new { id });
    var status = t.Arrive(Guest, rejoined.GetProperty("ticket").GetGuid());
    Check(status.GetProperty("recent").EnumerateArray().Any(x => x.GetString() == "Anvil"),
        "Returning guest lost the host's travel history");
    var other = t.Call(Visitor, "create", t.NewRoom);
    var otherStatus = t.Arrive(Visitor, other.GetProperty("ticket").GetGuid());
    Check(!otherStatus.GetProperty("recent").EnumerateArray().Any(x => x.GetString() == "Anvil"),
        "Party history crossed rooms");
});

Run("camps are private, server-derived, durable and single-return", t =>
{
    var room = t.Call(Host, "create", t.NewRoom);
    var id = room.GetProperty("id");
    var ticket = room.GetProperty("ticket").GetGuid();
    t.Arrive(Host, ticket);
    t.World.Safe = false;
    t.Reject(Host, "mark", new { ticket });
    t.World.Safe = true;
    var spot = t.World.Standing(Host, t.World.Target[Host])!;
    var marked = t.Call(Host, "mark", new { ticket, area = "L_AnvilWorld", position = new[] { 0, 0, 0 }, yaw = 0 });
    Check(!marked.GetProperty("canReturn").GetBoolean(), "Mark enabled an immediate trip");
    t.Reject(Host, "return", new { ticket });
    t.World.InLobby(Host);
    t.Restart();
    var guest = t.Call(Guest, "resume", new { id }).GetProperty("ticket").GetGuid();
    t.Arrive(Guest, guest);
    t.Reject(Guest, "return", new { ticket = guest });
    var other = t.Call(Host, "create", t.NewRoom).GetProperty("ticket").GetGuid();
    t.Arrive(Host, other);
    t.Reject(Host, "return", new { ticket = other });
    t.Engine.Disconnect(Host);
    t.World.InLobby(Host);
    ticket = t.Call(Host, "resume", new { id }).GetProperty("ticket").GetGuid();
    t.Reject(Host, "return", new { ticket });
    var resumed = t.Arrive(Host, ticket);
    Check(resumed.GetProperty("canReturn").GetBoolean(), "No trip offered after resuming");
    t.World.Safe = false;
    t.Reject(Host, "return", new { ticket });
    t.World.Safe = true;
    Check(t.World.Trips.Count == 0, "Unauthorised camp return");
    int loads = t.World.Moves;
    var journey = t.Call(Host, "return", new { ticket, area = "L_AnvilWorld" });
    Check(journey.GetProperty("travelling").GetBoolean() && t.World.Moves == loads, "Trip reloaded the world");
    void CheckInTransit()
    {
        t.Engine.Tick();
        var state = t.Call(Host, "arrival", new { ticket });
        Check(!state.GetProperty("ready").GetBoolean() && state.GetProperty("returning").GetBoolean(),
            "Camp return confirmed before the destination was joined");
        t.Reject(Host, "mark", new { ticket });
        t.Reject(Host, "leave", new { ticket });
        t.Reject(Host, "return", new { ticket });
    }
    CheckInTransit(); // Same area as the camp, no new area join yet.
    t.Engine.Joined(Host, "L_AnvilWorld"); // Event arrived ahead of the body's updated scope.
    CheckInTransit();
    t.World.Areas[Host] = "L_AnvilWorld";
    t.Engine.Joined(Host, "L_AnvilWorld");
    CheckInTransit();
    t.World.Areas[Host] = spot.Area;
    t.World.Actual[Host] = t.World.Main;
    t.Engine.Joined(Host);
    CheckInTransit();
    t.World.Actual[Host] = null;
    t.Engine.Joined(Host, spot.Area);
    CheckInTransit();
    t.World.Actual[Host] = t.World.Target[Host];
    t.Engine.Tick();
    var returned = t.Call(Host, "arrival", new { ticket });
    Check(returned.GetProperty("ready").GetBoolean() && !returned.GetProperty("canReturn").GetBoolean(),
        "Camp return did not settle exactly once");
    t.Reject(Host, "return", new { ticket });
    Check(t.World.Trips.Count == 1 && t.World.Trips[0] == (Host, t.World.Target[Host], spot),
        "Return must use the saved server position once");
});

Run("unreadable travel data leaves a safe route back to the lobby", t =>
{
    var room = t.Call(Host, "create", t.NewRoom);
    var ticket = room.GetProperty("ticket").GetGuid();
    t.CorruptSidecars(room.GetProperty("id").GetGuid(), t.World.Accounts[Host]);
    var state = t.Arrive(Host, ticket);
    Check(state.GetProperty("journalUnavailable").GetBoolean() && state.GetProperty("campUnavailable").GetBoolean(),
        "Broken journal or bookmark hidden");
    t.Reject(Host, "mark", new { ticket });
    t.Reject(Host, "return", new { ticket });
    t.Call(Host, "leave", new { ticket });
});

Run("v0.2 private catalogue loads and malformed identities fail closed", t =>
{
    var room = new
    {
        id = Guid.NewGuid(), name = "Legacy", capacity = 2, updated = DateTimeOffset.UtcNow,
        owner = t.World.Accounts[Host], members = new[] { t.World.Accounts[Guest] },
        inviteCode = "CAFE0123456789ABCDEF0123"
    };
    t.Catalog(room);
    t.Restart();
    t.Reject(Visitor, "resume", new { room.id });
    t.Call(Guest, "resume", new { room.id });

    void Invalid(params object[] rows)
    {
        t.Catalog(rows);
        try { t.Restart(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid catalogue accepted.");
    }
    Invalid(room with { id = Guid.Empty });
    Invalid(room with { owner = Guid.Empty });
    Invalid(room, room with { inviteCode = "BADE0123456789ABCDEF0123" });
    Invalid(room, room with { id = Guid.NewGuid() });
    Invalid(room with { members = new[] { Guid.Empty } });
    Invalid(room with { inviteCode = "invalid" });
    Invalid(room with { members = new[] { room.owner } });
    Invalid(room with { members = new[] { room.members[0], room.members[0] } });
});

Run("story hosts require membership and share one live connection across the party", t =>
{
    t.EnableStoryHosts();
    var room = t.Call(Host, "create", new { name = "The Company", capacity = 3, @private = true });
    var id = room.GetProperty("id").GetGuid();
    var code = room.GetProperty("inviteCode").GetString()!;
    Pending(room);
    var request = t.HostRequest(id, capacity: 3, slot: 0);
    Pending(t.Call(Host, "host", new { id }));
    Check(t.HostRequest(id, 3, 0) == request, "Polling replaced an outstanding request");

    t.Reject(Guest, "resume", new { id });
    t.Reject(Guest, "host", new { id });
    Check(t.Call(Guest, "rooms").GetProperty("rooms").GetArrayLength() == 0, "Private room leaked");
    t.Reply(id, request);
    Connected(t.Call(Host, "host", new { id }));
    t.Reject(Guest, "host", new { id });
    var guest = t.Call(Guest, "invite", new { code });
    Check(!guest.GetRawText().Contains(code), "Guest received the owner's invitation code");
    Pending(guest);
    var updated = t.HostRequest(id, 3, 0, memberCount: 1);
    Check(updated != request, "New member reused the previous connection");
    Pending(t.Call(Guest, "host", new { id }));
    t.Reply(id, request); // The previous heartbeat can race with the new membership write.
    Pending(t.Call(Guest, "host", new { id }));
    t.Reply(id, updated);
    Connected(t.Call(Guest, "host", new { id }));
    Connected(t.Call(Guest, "resume", new { id }));
    Check(t.HostRequest(id, 3, 0, memberCount: 1) == updated, "Rejoining changed the accepted request");
    foreach (int player in new[] { Host, Guest, Visitor })
    {
        var listing = t.Call(player, "rooms").GetRawText();
        Check(!listing.Contains(Fixture.Password) && !listing.Contains(Fixture.Address), "Host details leaked in list");
        Check(listing.Contains(code) == (player == Host), "Incorrect invitation visibility");
    }
    t.World.Accounts[Guest] = Guid.NewGuid();
    t.Reject(Guest, "host", new { id });
    t.Reject(Guest, "resume", new { id });
    Check(t.World.Moves == 0, "A dedicated host request moved a player between dimensions");
});

Run("a full private host grants neither new membership nor a pending connection", t =>
{
    t.EnableStoryHosts();
    var room = t.Call(Host, "create", new { name = "The Company", capacity = 2, @private = true });
    var id = room.GetProperty("id").GetGuid();
    var code = room.GetProperty("inviteCode").GetString()!;
    var request = t.HostRequest(id, 2, 0);
    t.Reply(id, request, online: 2);
    t.Reject(Guest, "invite", new { code });
    t.Reject(Host, "host", new { id }); // The party filled while the owner waited for a connection.
    t.Restart();
    t.Reply(id, request, online: 1);
    t.Reject(Guest, "host", new { id });
    t.Reject(Guest, "resume", new { id });
    Check(t.Call(Guest, "rooms").GetProperty("rooms").GetArrayLength() == 0, "Full room persisted membership");
    Pending(t.Call(Guest, "invite", new { code }));
    t.Reply(id, t.HostRequest(id, 2, 0, memberCount: 1), online: 2);
    t.Reject(Visitor, "invite", new { code });
    t.Reject(Guest, "host", new { id });
    t.Reply(id, t.HostRequest(id, 2, 0, memberCount: 1), online: 1);
    Connected(t.Call(Guest, "host", new { id }));
});

Run("story host ports follow catalogue order across joins and restarts", t =>
{
    t.EnableStoryHosts();
    var a = t.Call(Host, "create", t.NewRoom).GetProperty("id").GetGuid();
    var b = t.Call(Guest, "create", new { name = "Weye", capacity = 4 }).GetProperty("id").GetGuid();
    var first = t.HostRequest(a, 2, 0);
    var second = t.HostRequest(b, 4, 1);
    Check(first != second && a != b, "Two campaigns reused one request");
    t.Reject(Visitor, "host", new { id = a });
    Pending(t.Call(Visitor, "resume", new { id = a }));
    t.Restart();
    Pending(t.Call(Guest, "resume", new { id = b }));
    Pending(t.Call(Visitor, "resume", new { id = a }));
    t.HostRequest(a, 2, 0, memberCount: 1);
    t.HostRequest(b, 4, 1);
    Check(t.World.Moves == 0, "Host resume used a world transfer");
});

Run("pending story hosts follow the latest roster after a restart", t =>
{
    t.EnableStoryHosts();
    var id = t.Call(Host, "create", new { name = "The Company", capacity = 4 }).GetProperty("id").GetGuid();
    Pending(t.Call(Guest, "resume", new { id }));
    var first = t.HostRequest(id, 4, 0, memberCount: 1);
    Pending(t.Call(Visitor, "resume", new { id }));
    var second = t.HostRequest(id, 4, 0, memberCount: 2);
    Check(first != second, "A pending request omitted the second guest");
    t.Restart();
    t.Reply(id, first);
    Pending(t.Call(Visitor, "host", new { id }));
    t.Reply(id, second);
    Connected(t.Call(Visitor, "host", new { id }));
    t.WriteRequest(id, second, slot: 0, capacity: 4); // Old-format request for the owner alone.
    t.Reject(Visitor, "host", new { id });
    Pending(t.Call(Visitor, "resume", new { id }));
    Check(t.HostRequest(id, 4, 0, memberCount: 2) != second, "Roster mismatch did not reissue request");
});

Run("host replies must match the room and request and be fresh", t =>
{
    t.EnableStoryHosts();
    var id = t.Call(Host, "create", t.NewRoom).GetProperty("id").GetGuid();
    var request = t.HostRequest(id, 2, 0);
    t.Reply(id, Guid.NewGuid());
    Pending(t.Call(Host, "host", new { id }));
    t.Reply(id, request, otherRoom: Guid.NewGuid());
    Pending(t.Call(Host, "host", new { id }));
    t.Reply(id, request, ageSeconds: 16);
    Pending(t.Call(Host, "host", new { id }));
    t.Reply(id, t.HostRequest(id, 2, 0));
    Connected(t.Call(Host, "host", new { id }));
});

Run("wrong host slots and expired requests cannot reuse an old connection", t =>
{
    t.EnableStoryHosts();
    var id = t.Call(Host, "create", t.NewRoom).GetProperty("id").GetGuid();
    var request = t.HostRequest(id, 2, 0);
    t.Reply(id, request);
    t.WriteRequest(id, request, slot: 1);
    t.Reject(Host, "host", new { id });
    Pending(t.Call(Host, "resume", new { id }));
    var next = t.HostRequest(id, 2, 0);
    Check(next != request, "Wrong slot reused its request");
    t.WriteRequest(id, next, slot: 0, ageSeconds: 80);
    t.Reject(Host, "host", new { id });
    Pending(t.Call(Host, "resume", new { id }));
    var current = t.HostRequest(id, 2, 0);
    Check(current != next, "Expired request was not replaced");
    t.Reply(id, next);
    Pending(t.Call(Host, "host", new { id }));
    t.Reply(id, current);
    Connected(t.Call(Host, "host", new { id }));
});

Run("incomplete replies, failed launches and old online counts never report a live host", t =>
{
    t.EnableStoryHosts();
    var id = t.Call(Host, "create", t.NewRoom).GetProperty("id").GetGuid();
    var request = t.HostRequest(id, 2, 0);
    int Online() => t.Call(Host, "rooms").GetProperty("rooms")[0].GetProperty("active").GetInt32();

    t.Reply(id, request, failed: true);
    t.Reject(Host, "host", new { id });
    Check(Online() == 0, "Failed launch marked online");
    t.Reply(id, request, password: "");
    Pending(t.Call(Host, "host", new { id }));
    Check(Online() == 0, "Incomplete connection marked online");
    t.Reply(id, Guid.NewGuid());
    Check(Online() == 0, "Earlier request contributed an online count");
    t.Reply(id, request);
    Connected(t.Call(Host, "host", new { id }));
    Check(Online() == 1, "Live host not shown");
    t.Reply(id, request, online: 9);
    Check(Online() == 2, "More players listed than seats");
    t.Reply(id, request, online: -1);
    Check(Online() == 0, "Negative player count shown");
    t.Reply(id, request);
    t.World.Actual[Host] = null;
    t.Reject(Host, "host", new { id });
});

static void Pending(JsonElement card)
{
    Check(card.GetProperty("preparing").GetBoolean(), "Host should still be preparing");
    Check(!card.GetRawText().Contains(Fixture.Password) && !card.GetRawText().Contains(Fixture.Address),
        "Pending host exposed a connection");
}

static void Connected(JsonElement card)
{
    Check(card.GetProperty("connection").GetString() == Fixture.Address &&
        card.GetProperty("password").GetString() == Fixture.Password, "Incorrect host connection");
}

static void Run(string name, Action<Fixture> test, bool enabled = true)
{
    using var fixture = new Fixture();
    if (enabled) fixture.Enable();
    test(fixture);
    Console.WriteLine($"PASS {name}");
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

sealed class Fixture : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("coop-rooms-");
    public TestWorld World { get; } = new();
    public CampaignRooms<int, int> Engine { get; private set; } = null!;
    public object NewRoom => new { name = "Kvatch", capacity = 2 };

    public Fixture() => Restart();

    public void Enable()
    {
        File.WriteAllText(Path.Combine(dir.FullName, "isolated-test-only"), "");
        Restart();
    }

    // A directory where the catalogue file belongs forces an I/O error on all platforms.
    public void BlockCatalogWrite() => dir.CreateSubdirectory("campaigns.json");

    public void Catalog(params object[] rows) =>
        File.WriteAllText(Path.Combine(dir.FullName, "campaigns.json"), JsonSerializer.Serialize(rows));

    public void CorruptSidecars(Guid room, Guid account)
    {
        var camps = dir.CreateSubdirectory(Path.Combine("camps", room.ToString("N")));
        var routes = dir.CreateSubdirectory("travel");
        File.WriteAllText(Path.Combine(camps.FullName, $"{account:N}.json"), "{");
        File.WriteAllText(Path.Combine(routes.FullName, $"{room:N}.json"), "{");
    }

    public const string Address = "127.0.0.1:19100";
    public const string Password = "FixtureOnly0000000000000";

    public void EnableStoryHosts()
    {
        File.WriteAllText(Path.Combine(dir.FullName, "story-hosts"), "");
        Restart();
    }

    public Guid HostRequest(Guid room, int capacity, int slot, int memberCount = 0)
    {
        var path = Path.Combine(dir.FullName, "requests", $"{room:N}.json");
        var data = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path));
        var request = data.GetProperty("request").GetGuid();
        if (request == Guid.Empty || data.GetProperty("id").GetGuid() != room ||
            data.GetProperty("capacity").GetInt32() != capacity || data.GetProperty("slot").GetInt32() != slot ||
            (data.TryGetProperty("memberCount", out var count) ? count.GetInt32() : 0) != memberCount)
            throw new InvalidOperationException("Incorrect room, capacity, slot or nonce");
        return request;
    }

    public void Reply(Guid room, Guid request, int ageSeconds = 0, Guid? otherRoom = null,
        string password = Password, bool failed = false, int online = 1)
    {
        var folder = dir.CreateSubdirectory("replies");
        var path = Path.Combine(folder.FullName, $"{room:N}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            id = otherRoom ?? room, request, connection = Address, password, online,
            error = failed ? "Fixture launch failure" : null
        }));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(-ageSeconds));
    }

    public void WriteRequest(Guid id, Guid request, int slot, int ageSeconds = 0, int capacity = 2)
    {
        var path = Path.Combine(dir.FullName, "requests", $"{id:N}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { id, request, capacity, slot }));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(-ageSeconds));
    }

    public void Restart()
    {
        Engine = new(dir.FullName, World);
        Engine.Load();
    }

    public JsonElement Call(int player, string action, object? data = null)
    {
        World.Now += 500;
        var reply = Engine.Handle(player, action, JsonSerializer.Serialize(data ?? new { }));
        if (!reply.Ok) throw new InvalidOperationException($"{player} {action} failed. {reply.Payload}");
        return JsonSerializer.Deserialize<JsonElement>(reply.Payload);
    }

    public void Reject(int player, string action, object data)
    {
        World.Now += 500;
        if (Engine.Handle(player, action, JsonSerializer.Serialize(data)).Ok)
            throw new InvalidOperationException($"{player} {action} unexpectedly accepted.");
    }

    public JsonElement Arrive(int player, Guid ticket)
    {
        World.Actual[player] = World.Target[player];
        Engine.Joined(player);
        var result = Call(player, "arrival", new { ticket });
        if (!result.GetProperty("ready").GetBoolean()) throw new InvalidOperationException("Valid arrival refused");
        return result;
    }

    public void Dispose() => dir.Delete(recursive: true);
}

// Assignment happens before an area loads. These maps deliberately change independently.
sealed class TestWorld : ICampaignWorld<int, int>
{
    public long Now { get; set; } = 1000;
    public int Main => 0;
    public readonly Dictionary<int, Guid> Accounts = [];
    public readonly Dictionary<int, int> Target = [];
    public readonly Dictionary<int, int?> Actual = [];
    public readonly Dictionary<int, string> Areas = [];
    private readonly Dictionary<Guid, int> dimensions = [];
    public readonly List<(int Player, int Dimension, CampPoint Spot)> Trips = [];
    public bool Safe = true;
    public int Moves;

    public TestWorld()
    {
        for (int i = 1; i <= 3; i++)
        {
            Accounts[i] = Guid.NewGuid();
            InLobby(i);
        }
    }

    public void InLobby(int player)
    {
        Target[player] = Main;
        Actual[player] = Main;
        Areas[player] = "L_Tamriel";
    }

    public Guid? Account(int player) => Accounts.TryGetValue(player, out var id) ? id : null;
    public int? OverrideDimension;
    public int Resolve(Guid room) => OverrideDimension ??
        (dimensions.TryGetValue(room, out int id) ? id : dimensions[room] = dimensions.Count + 1);
    public void Move(int player, int target)
    {
        Moves++;
        Target[player] = target;
    }

    public bool Present(int player, int target) => Target[player] == target && Actual[player] == target;
    public string? Area(int player, int target) => Present(player, target) ? Areas[player] : null;
    public CampPoint? Standing(int player, int target) =>
        Safe && Area(player, target) is string area ? new(area, new Vector3(100, 150, 200), 90) : null;
    public void Travel(int player, int target, CampPoint spot) => Trips.Add((player, target, spot));
}
