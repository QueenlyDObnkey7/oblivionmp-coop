using System.Numerics;
using System.Text.Json.Nodes;
using RedDiamond.Coop.Server;

var test = Directory.CreateTempSubdirectory("rd-camp-");
var room = Guid.NewGuid();
var alternateRoom = Guid.NewGuid();
var owner = Guid.NewGuid();
var guest = Guid.NewGuid();
var camp = new PersonalCamp(test.FullName);
Vector3 initial = new(1.5f, -1234.0625f, 502.25f);
int assertions = 0;

void Check(bool ok, string name)
{
    if (!ok) throw new Exception("Failed: " + name);
    assertions++;
}

void Reject(Action operation)
{
    try { operation(); }
    catch (InvalidDataException) { assertions++; return; }
    throw new Exception("Accepted invalid camp data.");
}

try
{
    Check(camp.Read(room, owner) is null, "missing camp");
    Check(!test.EnumerateFileSystemInfos().Any(), "reading a missing camp creates nothing");
    Reject(() => camp.Read(Guid.Empty, owner));
    Reject(() => camp.Mark(room, Guid.Empty, "L_Tamriel", initial, 0));

    camp.Mark(room, owner, "L_Tamriel", initial, -45.25f);
    camp = new PersonalCamp(test.FullName);
    Check(camp.Read(room, owner) == new CampPoint("L_Tamriel", initial, -45.25f), "restart");
    Check(camp.Location(room, guest) is null, "separate players");
    Check(camp.Location(alternateRoom, owner) is null, "separate campaigns");
    camp.Mark(room, guest, "L_Weye", Vector3.One, 90f);
    camp.Mark(alternateRoom, owner, "Castle", Vector3.Zero, 180f);
    camp.Mark(room, owner, "Café", Vector3.UnitY, 12);
    Check(camp.Read(room, owner) == new CampPoint("Café", Vector3.UnitY, 12), "replace");
    Check(camp.Location(room, guest) == "L_Weye", "unaffected party member");
    Check(camp.Location(alternateRoom, owner) == "Castle", "unaffected second campaign");
    Check(!test.EnumerateFiles("*.tmp", SearchOption.AllDirectories).Any(), "no temporary files");

    foreach (string area in new[] { " ", "\t", "L_Tamriel\0", new string('é', 128) })
        Reject(() => camp.Mark(room, owner, area, initial, 0));
    foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        Reject(() => camp.Mark(room, owner, "Town", new(bad, 0, 0), 0));
        Reject(() => camp.Mark(room, owner, "Town", new(0, bad, 0), 0));
        Reject(() => camp.Mark(room, owner, "Town", new(0, 0, bad), 0));
        Reject(() => camp.Mark(room, owner, "Town", initial, bad));
    }
    Check(camp.Location(room, owner) == "Café", "bad input preserves old camp");

    string file = Path.Combine(test.FullName, "camps", room.ToString("N"), owner.ToString("N") + ".json");
    string valid = File.ReadAllText(file);
    void RejectRecord(string invalid)
    {
        File.WriteAllText(file, invalid);
        Reject(() => camp.Read(room, owner));
        Reject(() => camp.Mark(room, owner, "Town", initial, 0));
        Check(File.ReadAllText(file) == invalid, "preserve corrupt file");
    }
    foreach (string invalid in new[] { "{", "null", "{}", new string('x', 4097),
        valid.Replace("\"x\":0", "\"x\":1e999"),
        valid.Replace("\"x\":0", "\"x\":1,\"x\":0") })
        RejectRecord(invalid);

    foreach (var key in new[] { "version", "room", "account", "area", "x", "y", "z", "yaw" })
    {
        var node = JsonNode.Parse(valid)!.AsObject();
        node.Remove(key);
        RejectRecord(node.ToJsonString());
    }
    foreach (var (key, value) in new (string, JsonNode)[] {
        ("version", 2), ("room", alternateRoom), ("account", guest), ("area", " ") })
    {
        var node = JsonNode.Parse(valid)!.AsObject();
        node[key] = value;
        RejectRecord(node.ToJsonString());
    }
    Console.WriteLine($"PASS: {assertions} camp persistence, isolation and corruption checks.");
}
finally
{
    if (test.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath())
        && test.Name.StartsWith("rd-camp-", StringComparison.Ordinal))
        test.Delete(recursive: true);
}
