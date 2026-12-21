using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using RedDiamond.Coop.Server;
using Ask = RedDiamond.Coop.Server.StoryHosts.Provision;
using Reply = RedDiamond.Coop.Server.StoryHosts.Reply;

// ReadyM owns one world, its players and quests per working directory.
// Only the lobby talks to this supervisor. Its requests never contain paths.
internal static class Program
{
    private sealed record Campaign(Guid Id, int Capacity, Guid Owner, Guid[] Members);
    private sealed record Binding(Guid Id, int Slot, int Capacity);
    private sealed record Live(Guid Room, Guid Boot, int Online);
    private sealed class Instance(Process process, Guid boot, string password, Guid[] members)
    {
        internal readonly Process Server = process;
        internal readonly Guid Boot = boot;
        internal readonly string Password = password;
        internal Guid[] Members = members;
        internal long NextReport;
        internal Guid Request;
    }

    private static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
    private static readonly string Lobby = Path.Combine(Root, "Lobby");
    private static readonly string Data = Path.Combine(Lobby,"data","red-diamond-coop");
    private static readonly string Rooms = Path.Combine(Root,"Rooms");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<Guid,Instance> Running = [];
    private static readonly Dictionary<Guid,Guid> Failed = [];
    private static volatile bool stopping;
    private static string FileFor(string kind, Guid id) => Path.Combine(Data,kind,id.ToString("N")+".json");
    private static T Read<T>(string path)
    {
        using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
        if (stream.Length > 128*1024) throw new InvalidDataException();
        return JsonSerializer.Deserialize<T>(stream,Json) ?? throw new InvalidDataException();
    }

    private static bool Bound(int port, bool both)
    {
        var net = IPGlobalProperties.GetIPGlobalProperties();
        var tcp = net.GetActiveTcpListeners().Any(p => p.Port == port);
        var udp = net.GetActiveUdpListeners().Any(p => p.Port == port);
        return both ? tcp && udp : tcp || udp;
    }

    private static Process Start(string folder, int port)
    {
        if (Bound(port,false)) throw new IOException($"Port {port} is busy.");
        if (stopping) throw new OperationCanceledException();
        // Share the console to deliver Ctrl+C to ReadyM for its normal save drain.
        return Process.Start(new ProcessStartInfo(Path.Combine(folder,"server.exe"))
        {
            WorkingDirectory = folder, UseShellExecute = false
        }) ?? throw new IOException("Could not start ReadyM.");
    }

    private static void NoLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
    }

    private static void CheckTree(string path)
    {
        NoLink(path);
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            NoLink(entry);
            if (Directory.Exists(entry)) CheckTree(entry);
        }
    }

    private static void CopyTree(string source, string target, Dictionary<string,string> expected)
    {
        NoLink(source);
        Directory.CreateDirectory(target);
        foreach (var path in Directory.EnumerateFileSystemEntries(source))
        {
            var attr = File.GetAttributes(path);
            if ((attr & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
            string output = Path.Combine(target, Path.GetFileName(path));
            if ((attr & FileAttributes.Directory) != 0) CopyTree(path,output,expected);
            else
            {
                string relative = Path.GetRelativePath(Path.Combine(Root,"Template"),path).Replace('\\','/');
                if (!expected.Remove(relative,out var hash)) throw new InvalidDataException();
                File.Copy(path,output);
                using var stream = File.OpenRead(output);
                if (Convert.ToHexString(SHA256.HashData(stream)) != hash) throw new InvalidDataException();
            }
        }
    }

    private static string Prepare(string path, Binding identity, int port)
    {
        NoLink(Rooms);
        var marker = FileFor("bindings",identity.Id);
        bool known = File.Exists(marker);
        if (known && Read<Binding>(marker) != identity) throw new InvalidDataException();
        if (!Directory.Exists(path))
        {
            if (known) throw new InvalidDataException("A registered world is missing.");
            var pending = Path.Combine(Rooms,".new-"+Guid.NewGuid().ToString("N"));
            var expected = Read<Dictionary<string,string>>(Path.Combine(Root,"template-files.json"));
            CopyTree(Path.Combine(Root,"Template"),pending,expected);
            if (expected.Count != 0) throw new InvalidDataException();
            var file = Path.Combine(pending,"config.json");
            var cfg = Read<JsonObject>(file);
            cfg["Server"]!["Port"] = port;
            cfg["Server"]!["Password"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
            cfg["ServerList"]!["Enabled"] = false;
            cfg["ServerList"]!["MaxPlayers"] = identity.Capacity;
            cfg["Save"]!["RootPath"] = "saves";
            StoryHosts.Write(file,cfg);
            StoryHosts.Write(Path.Combine(pending,"room.json"),identity);
            Directory.Move(pending,path);
        }
        CheckTree(path);
        if (Read<Binding>(Path.Combine(path,"room.json")) != identity) throw new InvalidDataException();
        var config = Read<JsonObject>(Path.Combine(path,"config.json"));
        var mod = Read<JsonObject>(Path.Combine(path,"mods","CoopQuestSync","server","config.json"));
        var password = (string?)config["Server"]?["Password"];
        if ((int?)config["Server"]?["Port"] != port || password?.Length != 24 ||
            (bool?)config["ServerList"]?["Enabled"] != false ||
            (int?)config["ServerList"]?["MaxPlayers"] != identity.Capacity ||
            (string?)config["Save"]?["RootPath"] != "saves" ||
            (bool?)mod["NativeCampaign"] != true || (bool?)mod["AutoSync"] != true ||
            (int?)mod["WebPort"] != 0 || (string?)mod["StateFile"] != "coop-quest-sync-state.json")
            throw new InvalidDataException("Unexpected room settings.");
        if (!known) StoryHosts.Write(marker,identity);
        return password;
    }

    private static void Access(string folder, Campaign campaign, Guid boot, Guid[] accounts) =>
        StoryHosts.Write(Path.Combine(folder,"room-access.json"),
            new { Room=campaign.Id, Boot=boot, campaign.Capacity, Members=accounts });

    private static void Fail(Ask ask, string reason)
    {
        Console.Error.WriteLine($"[Story] Room {ask.Id:N} unavailable. {reason}");
        StoryHosts.Write(FileFor("replies",ask.Id),new Reply(ask.Id,ask.Request,null,null,"Room unavailable."));
        Failed[ask.Id] = ask.Request;
    }

    private static void Service(Campaign room, int slot, DateTime epoch)
    {
        string request = FileFor("requests",room.Id);
        if (File.GetLastWriteTimeUtc(request) < epoch) return;
        var ask = Read<Ask>(request);
        if (ask.Id != room.Id || ask.Request == Guid.Empty || ask.Slot != slot || ask.Capacity != room.Capacity ||
            ask.MemberCount != room.Members.Length ||
            Failed.GetValueOrDefault(room.Id) == ask.Request) return;
        int port = 19100+slot;
        string dir = Path.Combine(Rooms,room.Id.ToString("N"));
        Guid[] members = [room.Owner,..room.Members];
        if (!Running.TryGetValue(room.Id, out var instance))
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(request) > TimeSpan.FromMinutes(1)) return;
            try
            {
                if (Bound(port,false)) throw new IOException("Room port in use.");
                var password = Prepare(dir,new(room.Id,slot,room.Capacity),port);
                var boot = Guid.NewGuid();
                Access(dir,room,boot,members);
                instance = new(Start(dir,port),boot,password,members);
                Running.Add(room.Id,instance);
                Console.WriteLine($"[Story] Starting room {room.Id:N} on port {port}.");
            }
            catch (Exception e) { Fail(ask,"Check the room files and port. "+e.GetType().Name); return; }
        }
        if (instance.Server.HasExited)
        {
            Running.Remove(room.Id);
            instance.Server.Dispose();
            Fail(ask,"ReadyM exited. Check this room's log.");
            return;
        }
        if (!members.SequenceEqual(instance.Members))
        {
            Access(dir,room,instance.Boot,members);
            instance.Members = members;
        }
        long now = Environment.TickCount64;
        if (instance.Request == ask.Request && now < instance.NextReport) return;
        string livePath = Path.Combine(dir,"room-live.json");
        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(livePath) > TimeSpan.FromSeconds(10)) return;
        var live = Read<Live>(livePath);
        if (live.Room != room.Id || live.Boot != instance.Boot || !Bound(port,true)) return;
        var reply = new Reply(room.Id,ask.Request,$"127.0.0.1:{port}",instance.Password,null,
            Math.Clamp(live.Online,0,room.Capacity));
        StoryHosts.Write(FileFor("replies",room.Id),reply);
        if (instance.Request != ask.Request) Console.WriteLine($"[Story] Room {room.Id:N} ready.");
        instance.Request = ask.Request;
        instance.NextReport = now+2500;
    }

    private static void Poll(DateTime epoch)
    {
        var file = Path.Combine(Data,"campaigns.json");
        if (!File.Exists(file)) return;
        var rooms = Read<Campaign[]>(file);
        if (rooms.Length > 24 || rooms.Select(r => r.Id).Distinct().Count() != rooms.Length)
            throw new InvalidDataException();
        for (int i=0; i<rooms.Length && !stopping; i++)
        {
            var room = rooms[i];
            if (room.Id == Guid.Empty || room.Owner == Guid.Empty || room.Capacity is <2 or >4 ||
                room.Members is not { Length: <=32 } || room.Members.Contains(Guid.Empty)) continue;
            try { Service(room,i,epoch); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            { Console.Error.WriteLine($"[Story] Cannot read room {room.Id:N}. {ex.GetType().Name}"); }
        }
    }

    public static int Main()
    {
        Console.CancelKeyPress += (_,e) => { stopping = true; e.Cancel = true; };
        try
        {
            using var guard = new FileStream(Path.Combine(Root,"story.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
            if (!File.Exists(Path.Combine(Data,"story-hosts")) || !File.Exists(Path.Combine(Data,"isolated-test-only")))
                throw new InvalidDataException();
            var cfg = Read<JsonObject>(Path.Combine(Lobby,"config.json"));
            if ((int?)cfg["Server"]?["Port"] != 9071 || string.IsNullOrWhiteSpace((string?)cfg["Server"]?["Password"]) ||
                (bool?)cfg["ServerList"]?["Enabled"] != false) throw new InvalidDataException();
            StoryHosts.Write(Path.Combine(Data,"manager-session.json"),Guid.NewGuid());
            DateTime epoch = File.GetLastWriteTimeUtc(Path.Combine(Data,"manager-session.json"));
            using var lobby = Start(Lobby,9071);
            Console.WriteLine("[Story] Lobby 127.0.0.1:9071. Password in Lobby/config.json. Ctrl+C saves and stops all worlds.");
            bool warned = false;
            while (!stopping)
            {
                if (lobby.HasExited)
                {
                    if (Running.Count == 0) return lobby.ExitCode;
                    if (!warned) Console.Error.WriteLine("[Story] Lobby stopped. Press Ctrl+C to save the remaining worlds.");
                    warned = true;
                }
                else
                {
                    try { Poll(epoch); }
                    catch (Exception e) { Console.Error.WriteLine("[Story] Invalid campaign catalog. "+e.GetType().Name); }
                }
                Thread.Sleep(500);
            }
            Console.WriteLine("[Story] Waiting for ReadyM to finish saving.");
            foreach (var child in Running.Values.Select(r => r.Server).Append(lobby)) child.WaitForExit();
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[Story] Check the installation, lock and lobby port. "+e.GetType().Name);
            return 1;
        }
    }
}
