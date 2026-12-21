using System.Text.Json;

namespace CoopQuestSync.Server;

/// <summary>
/// Isolated hosts run one physical world each. The game still performs its own stage scripts.
/// Only permit the ESP's extra player effects once the live party has taken over.
/// </summary>
internal static class NativeQuestPolicy
{
    internal static void Configure(CoopSettings settings)
    {
        settings.PrisonStartSave = true;
        settings.NewCharacterSetup = true;
        settings.NewStart = "ask";
        settings.PrisonStart = "fresh";
        // ReadyM already propagates nearby dialogue results. Never synthesize another copy.
        settings.ShareDialogueRewards = settings.ShareQuestItems = false;
        foreach (string category in CoopSettings.Categories)
        {
            // SetFactionRank assigns the absolute rank. Unlike rewards and stat adjustments
            // it can be replayed to restore access without incrementing a value.
            settings.Join[category] = settings.Rejoin[category] = category == "ranks";
        }
    }

    internal static bool Permit(CoopSettings settings, bool restoring, bool catchingUp, string category)
        => restoring || catchingUp ? category == "ranks" : settings.Allowed("live", category);

    internal static bool ClearForReplay(TokenMap map, Dictionary<uint,int> own)
        => !map.AllowLocalIds.Any(pair => pair.Key != "ranks" && own.GetValueOrDefault(pair.Value) > 0);

    internal static void ValidateProgress(JsonElement state, TokenMap map)
    {
        if (state.ValueKind != JsonValueKind.Object ||
            !state.TryGetProperty("Shared", out var shared) || shared.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Missing campaign progress.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var quest in shared.EnumerateObject())
        {
            if (!names.Add(quest.Name) || !map.TryNormalizeQuest(quest.Name, out var name) ||
                !map.IsShared(name) || quest.Value.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Unknown, private or duplicate shared quest.");
            foreach (var value in quest.Value.EnumerateArray())
                if (!value.TryGetInt32(out var stage) || !map.TryGetToken(new QuestStage(name, stage), out _))
                    throw new InvalidDataException("Unknown shared quest stage.");
        }
    }

    internal static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, new JsonSerializerOptions { WriteIndented = true });
                stream.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite:true);
        }
        finally { File.Delete(tmp); }
    }
}
