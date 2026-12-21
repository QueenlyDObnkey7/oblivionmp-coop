namespace CoopQuestSync.Client;

// The co-op add-on resolves the player's installed video and localized audio in UE.
// Exchange only an opaque, single-use request. A missing player cannot block creation.
internal static class OpeningFilm
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ReadyM.Launcher", "Oblivion", "Mods", "CoopQuestSyncUI");
    private static readonly string Request = Path.Combine(Folder, "opening.request");
    private static readonly string Status = Path.Combine(Folder, "opening.status");
    private static string? ticket;
    private static long started, nextCheck;
    private static bool playing;
    internal static bool Playing => playing;
    internal static bool Begin()
    {
        if (ticket != null) return true;
        try
        {
            if (!File.Exists(Path.Combine(Folder, "Scripts", "opening.lua"))) return false;
            var nonce = Guid.NewGuid().ToString("N");
            File.WriteAllText(Request + ".tmp", nonce);
            File.Move(Request + ".tmp", Request, true);
            ticket = nonce;
            started = nextCheck = Environment.TickCount64;
            playing = false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
    internal static bool Finished
    {
        get
        {
            var now = Environment.TickCount64;
            if (ticket == null || now-started >= (playing ? 132000 : 5000)) return true;
            if (now < nextCheck) return false;
            nextCheck = now + 125;
            try
            {
                if (File.Exists(Status))
                {
                    var reply = File.ReadAllText(Status).Trim();
                    if (reply == ticket + " playing") playing = true;
                    return reply == ticket + " done" || reply == ticket + " unavailable";
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
    internal static void Stop()
    {
        if (ticket == null) return;
        try
        {
            if (File.Exists(Request) && File.ReadAllText(Request) == ticket) File.Delete(Request);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        ticket = null;
    }
}
