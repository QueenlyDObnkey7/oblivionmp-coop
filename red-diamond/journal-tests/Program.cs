using System.Text.Json;
using RedDiamond.Coop.Server;

int passed = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
    passed++;
}
void Reject<T>(Action read, string message) where T : Exception
{
    try { read(); }
    catch (T) { passed++; return; }
    throw new InvalidOperationException(message);
}

var temp = Directory.CreateTempSubdirectory("rd-coop-journal-");
try
{
    var root = temp.FullName;
    var journal = new CampaignJournal(root);
    var a = Guid.NewGuid();
    var b = Guid.NewGuid();
    string PathFor(Guid room) => Path.Combine(root, "travel", $"{room:N}.json");
    void Route(Guid room, params string[] expected) =>
        Check(journal.Recent(room).SequenceEqual(expected), "Unexpected route");

    Route(a);
    Reject<ArgumentException>(() => journal.Recent(Guid.Empty), "Empty campaign accepted");
    foreach (var bad in new[] { "", "L_MyAccount", "L_PersistentDungeon-1", "L_PersistentDungeon-000005290",
                                "AreaId[L_Tamriel]extra", "L_PersistentDungeon- 5290", "<img>", "L_Tamriel\n" })
        journal.Visit(a, bad);
    Check(!Directory.Exists(Path.Combine(root, "travel")), "Unknown area caused a write");
    Check(CampaignJournal.Label("L_ICMarketDistrict") == "Imperial City · Market District", "District");
    journal.Visit(a, "AreaId[L_PersistentDungeon-00005290]");
    Route(a, "Imperial Prison");
    var sentinel = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    File.SetLastWriteTimeUtc(PathFor(a), sentinel);
    journal.Visit(a, "L_PersistentDungeon-1fbb9");
    Check(File.GetLastWriteTimeUtc(PathFor(a)) == sentinel, "Repeated landmark rewrote the file");

    journal.Visit(a, "L_PersistentDungeon-272F2");
    journal.Visit(a, "L_Tamriel");
    journal.Visit(a, "L_AnvilWorld");
    journal.Visit(a, "L_ChorrolWorld");
    journal.Visit(a, "L_Tamriel");
    Route(a, "Cyrodiil", "Chorrol", "Anvil", "Imperial Sewers", "Imperial Prison");
    journal.Visit(a, "L_BrumaWorld");
    string[] route = ["Bruma", "Cyrodiil", "Chorrol", "Anvil", "Imperial Sewers"];
    Route(a, route);
    journal.Visit(b, "L_SkingradWorld");
    Route(b, "Skingrad");
    journal.Recent(a)[0] = "overwrite";
    Route(a, route);

    // Simulate interruption before atomic replace, then a fresh process.
    File.WriteAllText(PathFor(a) + ".tmp", "{");
    journal = new CampaignJournal(root);
    Route(a, route);
    Route(b, "Skingrad");
    journal.Visit(a, "L_BravilWorld");
    Route(a, "Bravil", "Bruma", "Cyrodiil", "Chorrol", "Anvil");

    // A failed commit cannot silently alter the cached view or the last committed route.
    Directory.CreateDirectory(PathFor(b) + ".tmp");
    try { journal.Visit(b, "L_Tamriel"); throw new InvalidOperationException("Expected write failure"); }
    catch (Exception e) when (e is UnauthorizedAccessException or IOException) { passed++; }
    Route(b, "Skingrad");
    Check(new CampaignJournal(root).Recent(b).SequenceEqual(["Skingrad"]), "Disk changed on failed write");
    Directory.Delete(PathFor(b) + ".tmp");
    journal.Visit(b, "L_Tamriel");
    Route(b, "Cyrodiil", "Skingrad");

    File.Copy(PathFor(a), PathFor(b), overwrite: true);
    journal = new CampaignJournal(root);
    Reject<InvalidDataException>(() => journal.Recent(b), "Accepted another campaign's file");
    foreach (var bad in new[] { new { Version = 2, Room = b, Stops = new[] { "Anvil" } },
                                new { Version = 1, Room = b, Stops = new[] { "Anvil", "Anvil" } },
                                new { Version = 1, Room = b, Stops = new[] { "<bad>" } } })
    {
        var bytes = JsonSerializer.Serialize(bad);
        File.WriteAllText(PathFor(b), bytes);
        Reject<InvalidDataException>(() => journal.Visit(b, "L_Tamriel"), "Accepted damaged or newer format");
        Check(File.ReadAllText(PathFor(b)) == bytes, "Overwrote unrecognized file");
    }
    File.WriteAllText(PathFor(b), "{");
    Reject<JsonException>(() => journal.Recent(b), "Invalid JSON accepted");
    File.WriteAllText(PathFor(b), new string(' ', 4097));
    Reject<InvalidDataException>(() => journal.Recent(b), "Oversized journal accepted");
    Route(a, "Bravil", "Bruma", "Cyrodiil", "Chorrol", "Anvil");
    Console.WriteLine($"Campaign journal: {passed} checks passed.");
}
finally { temp.Delete(recursive: true); }
