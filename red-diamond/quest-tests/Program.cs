using CoopQuestSync.Server;
using System.Text.Json;

var map = TokenMap.LoadEmbedded();
int passed = 0;
void Check(bool ok, string invariant)
{
    if (!ok) throw new InvalidOperationException(invariant);
    passed++;
}
void Validate(string payload)
{
    using var doc = JsonDocument.Parse(payload);
    NativeQuestPolicy.ValidateProgress(doc.RootElement, map);
}
void Reject(string payload)
{
    try { Validate(payload); }
    catch (InvalidDataException) { passed++; return; }
    throw new InvalidOperationException("Invalid quest state accepted");
}
StoryAdmission.RunTests(Check);
var settings = new CoopSettings { PrisonStartSave = false, NewCharacterSetup = false };
NativeQuestPolicy.Configure(settings);
Check(settings.PrisonStartSave && settings.NewCharacterSetup, "Native start was not configured");
Check(settings.PrisonStart == "fresh" && settings.NewStart == "ask", "Fresh intro");
Check(!settings.ShareDialogueRewards && !settings.ShareQuestItems, "Duplicate item channels");
Check(map.AllowLocalIds.Count == CoopSettings.Categories.Length, "ESP and settings disagree");
foreach (var (category, token) in map.AllowLocalIds)
{
    Check(NativeQuestPolicy.Permit(settings, false, false, category), "Live " + category);
    // Even if the old host had all switches enabled, replay stays protected.
    settings.Join[category] = settings.Rejoin[category] = true;
    Check(NativeQuestPolicy.Permit(settings, true, false, category) == (category == "ranks"), "Rejoin " + category);
    Check(NativeQuestPolicy.Permit(settings, false, true, category) == (category == "ranks"), "Join " + category);
    Check(NativeQuestPolicy.ClearForReplay(map, new() { [token] = 1 }) == (category == "ranks"), "Prior live flag " + category);
    Check(NativeQuestPolicy.ClearForReplay(map, new() { [token] = 0 }), "Removed flag " + category);
}
Check(!map.IsShared("MQ01") && !map.IsShared("CharacterGen"), "Tutorial must remain personal");
Check(map.IsShared("MQ02"), "Main quest must be shared");
Reject("{}");
Reject("""{"Shared":{"MQ01":[88]}}""");
Reject("""{"Shared":{"CharacterGen":[1]}}""");
Reject("""{"Shared":{"MS16":[15],"ms16":[15]}}""");
Reject("""{"Shared":{"MS16":[-999]}}""");
Reject("""{"Shared":{"MS16":null}}""");
Reject("""{"Shared":{"UnknownQuest":[2]}}""");
var root = Directory.CreateTempSubdirectory("red-diamond-quest-");
try
{
    string PathFor(string room) => Path.Combine(root.FullName, room, "coop-quest-sync-state.json");
    string Read(string room)
    {
        string text = File.ReadAllText(PathFor(room));
        Validate(text);
        return text;
    }
    // Use the exact campaign host layout with two independent working directories.
    NativeQuestPolicy.Write(PathFor("A"), new { Shared = new { MS16 = new[] {15} } });
    NativeQuestPolicy.Write(PathFor("B"), new { Shared = new { MS93 = new[] {10} } });
    var roomA = Read("A");
    var roomB = Read("B");
    Check(roomA.Contains("MS16") && !roomA.Contains("MS93"), "A progress");
    Check(roomB.Contains("MS93") && !roomB.Contains("MS16"), "B progress");
    try
    {
        NativeQuestPolicy.Write(PathFor("A"), new { invalid = double.NaN });
        throw new InvalidOperationException("Invalid write accepted");
    }
    catch (ArgumentException) { }
    Check(Read("A") == roomA, "Interrupted serialization changed the previous state");
    Check(!Directory.EnumerateFiles(root.FullName, "*.tmp", SearchOption.AllDirectories).Any(), "Temporary file retained");
    NativeQuestPolicy.Write(PathFor("A"), new { Shared = new { MS93 = new[] {10, 20} } });
    Check(Read("A").Contains("20") && Read("B") == roomB, "Restart after changing one campaign");
}
finally { root.Delete(recursive:true); }
Console.WriteLine($"PASS {passed} native quest checks against {map.Quests.Count} quest definitions and {map.StageCount} stages.");
