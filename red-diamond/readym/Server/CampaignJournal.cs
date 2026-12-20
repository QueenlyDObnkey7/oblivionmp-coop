using System.Text.Json;

namespace RedDiamond.Coop.Server;

/// <summary>
/// Server game loop only. The caller checks the account and the actual joined dimension
/// before recording a visit or returning a party's route. Never records player identity.
/// </summary>
internal sealed class CampaignJournal(string root)
{
    private const int Limit = 5;
    private const int Schema = 1;
    private readonly string directory = Path.Combine(root, "travel");
    private readonly Dictionary<Guid, string[]> cache = [];
    private sealed record Trail(int Version, Guid Room, string[] Stops);

    public string[] Recent(Guid room) => [.. Load(room)];

    public void Visit(Guid room, string area)
    {
        if (Label(area) is not { } stop) return;
        var before = Load(room);
        if (before.FirstOrDefault() == stop) return;

        string[] after = [stop, .. before.Where(x => x != stop).Take(Limit - 1)];
        Directory.CreateDirectory(directory);
        var path = FileFor(room);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, new Trail(Schema, room, after));
            stream.Flush(flushToDisk: true);
        }
        // A failed write leaves the previous route visible and the next visit retryable.
        File.Move(temp, path, overwrite: true);
        cache[room] = after;
    }

    private string FileFor(Guid room) => Path.Combine(directory, $"{room:N}.json");

    private string[] Load(Guid room)
    {
        if (room == Guid.Empty) throw new ArgumentException("A campaign is required.", nameof(room));
        if (cache.TryGetValue(room, out var stops)) return stops;

        try
        {
            using var stream = File.OpenRead(FileFor(room));
            if (stream.Length > 4096) throw new InvalidDataException("Travel journal is too large.");
            var trail = JsonSerializer.Deserialize<Trail>(stream);
            if (trail is not { Version: Schema, Stops: { Length: <= Limit } }
                || trail.Room != room || trail.Stops.Distinct().Count() != trail.Stops.Length
                || trail.Stops.Any(x => !Places.ContainsValue(x)))
                throw new InvalidDataException("Invalid campaign travel journal.");
            return cache[room] = trail.Stops;
        }
        catch (FileNotFoundException) { return cache[room] = []; }
        catch (DirectoryNotFoundException) { return cache[room] = []; }
    }

    // Only known labels can reach the lobby. An unknown area is not evidence of
    // where a party went, even when its raw ID happens to look like a name.
    internal static string? Label(string area)
    {
        if (string.IsNullOrEmpty(area) || area.Length > 256) return null;
        if (area.StartsWith("AreaId[", StringComparison.Ordinal) && area.EndsWith(']'))
            area = area[7..^1];

        const string prefix = "L_PersistentDungeon-";
        if (area.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var id = area.AsSpan(prefix.Length);
            if (id.Length is < 1 or > 8 || !uint.TryParse(id,
                System.Globalization.NumberStyles.AllowHexSpecifier, null, out var cell)) return null;
            area = prefix + cell.ToString("X");
        }
        return Places.GetValueOrDefault(area);
    }

    private static readonly Dictionary<string, string> Places = BuildPlaces();

    private static Dictionary<string, string> BuildPlaces()
    {
        var places = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["L_Tamriel"] = "Cyrodiil",
            ["L_AnvilWorld"] = "Anvil",
            ["L_BravilWorld"] = "Bravil",
            ["L_BrumaWorld"] = "Bruma",
            ["L_CheydinhalWorld"] = "Cheydinhal",
            ["L_ChorrolWorld"] = "Chorrol",
            ["L_LeyawiinWorld"] = "Leyawiin",
            ["L_SkingradWorld"] = "Skingrad",
            ["L_ICArboretumDistrict"] = "Imperial City · Arboretum",
            ["L_ICElvenGardensDistrict"] = "Imperial City · Elven Gardens",
            ["L_ICImperialPrisonDistrict"] = "Imperial City · Prison District",
            ["L_ICMarketDistrict"] = "Imperial City · Market District",
            ["L_ICTalosPlazaDistrict"] = "Imperial City · Talos Plaza",
            ["L_ICTempleDistrict"] = "Imperial City · Temple District",
            ["L_ICTheArcaneUniversity"] = "Arcane University",
            ["L_SENSCrucible"] = "New Sheoth · Crucible"
        };

        // Verified base-game IDs from mod/Content/cells.json. Merge rooms in the
        // same landmark so a single dungeon cannot displace the entire route.
        void Landmark(string name, params uint[] cells)
        {
            foreach (var cell in cells) places.Add($"L_PersistentDungeon-{cell:X}", name);
        }

        Landmark("Imperial Prison", 0x5290, 0x1FBB9, 0x22288, 0x22282, 0x22FF6, 0x380BD);
        Landmark("Imperial Sewers", 0x272F2, 0x185368, 0xABB2, 0xABB3, 0x6ADD3, 0x817C0,
            0x96226, 0x96228, 0x96229, 0x9622A, 0x9622B, 0x96AC2, 0x96AC3, 0x96AC4, 0x96AC5);
        Landmark("Vilverin", 0x1663A, 0x463F3, 0x463F4, 0x463F5);
        Landmark("Weye", 0x313B2);
        Landmark("Wawnet Inn", 0x31349);
        Landmark("Weynon Priory", 0x2525B, 0x260DE, 0x260DF, 0x28577);
        Landmark("Kvatch", 0x32D3A, 0x2556E, 0x2A2B9, 0x2A5C5);
        Landmark("Kvatch Chapel", 0x1EFC1, 0x27807, 0x27808, 0x2A24B);
        Landmark("Castle Kvatch", 0x2B53B, 0x27676, 0x2C52F, 0x2CDCA, 0x2CDCB, 0x2CDCC);
        Landmark("Cloud Ruler Temple", 0xADC, 0xADD, 0x1EFDB, 0x313AE, 0x3FE50);
        Landmark("Lake Arrius Caverns", 0x1E8CD, 0x1FBA4);
        Landmark("Sancre Tor", 0x24803);
        Landmark("Miscarcand", 0x160A2, 0x160A3, 0x160A4);
        Landmark("Temple of the One", 0x153B8);
        Landmark("Arena Bloodworks", 0x37868);
        Landmark("Castle Anvil", 0xC0F0, 0x308CC);
        Landmark("Castle Bravil", 0x2FF50);
        Landmark("Castle Bruma", 0x35FC5, 0x36260);
        Landmark("Castle Cheydinhal", 0x3635, 0x31B55);
        Landmark("Castle Chorrol", 0x2898F, 0x189258);
        Landmark("Castle Leyawiin", 0x30536);
        Landmark("Castle Skingrad", 0x84476);
        return places;
    }
}
