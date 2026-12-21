using System.Text.Json;
using RedDiamond.Coop.Server;
using ReadyM.Api.Idents;
using OblivionMP.SDK.Serverside.World;

var cwd = Environment.CurrentDirectory;
var dir = Directory.CreateTempSubdirectory("rd-travel-");
try
{
    Environment.CurrentDirectory = dir.FullName;
    File.WriteAllText("isolated-test-only","");
    File.WriteAllText("seamless-worlds","");
    var w = new CampaignService.World();
    var intro = new RoomIntroRpc();
    var players = new RoomProfiles(dir.FullName);
    var spawns = new SpawnPoints();
    var player = new PlayerId(1);
    RoomTravel Service() => new(dir.FullName,w,spawns,new(),intro,new());
    using var first = Service();
    var lobby = new CampaignRooms<PlayerId,DimensionId>(dir.FullName,w,first);
    lobby.Load();
    first.Joined(player);
    JsonElement Call(string action,object payload,bool reject=false)
    {
        w.Now += 500;
        var response = lobby.Handle(player,action,JsonSerializer.Serialize(payload));
        Assert(response.Ok != reject,action+" returned unexpected status");
        return reject ? default : JsonSerializer.Deserialize<JsonElement>(response.Payload);
    }
    void Tick()
    {
        w.Now += 750;
        lobby.Tick();
    }
    void Arrive(string area)
    {
        w.Actual=w.Assigned;
        w.Cell=area;
        lobby.Joined(player);
        Tick();
        Tick();
    }
    void Leave(Guid ticket)
    {
        Call("leave",new {ticket});
        w.Actual=w.Main;
        Tick();
        Assert(Call("arrival",new {ticket}).GetProperty("left").GetBoolean(),"Return to lobby");
        Assert(w.Body.Snapshot=="Seed" && spawns.Target==null,"Seed restoration");
    }

    var a = Call("create",new {name="A",capacity=2});
    var roomA=a.GetProperty("id").GetGuid();
    var visitA=a.GetProperty("ticket").GetGuid();
    Tick(); Tick();
    Assert(!first.State(player).Ready && intro.Requests.Count==0,"Loading outside intended dimension");
    w.Body.Snapshot="Unwanted engine projection";
    Arrive("L_Tamriel");
    Assert(w.Body.Snapshot=="Seed" && !first.State(player).Ready,"Wrong prison cell");
    w.Cell="L_PersistentDungeon-1FBB9";
    Tick();
    var (nonceA,prison)=intro.Requests.Single();
    Assert(prison && first.State(player).Ready,"Prison creator");
    w.Body.Snapshot="Knight";
    w.Actual=w.Main; // The acknowledgement can arrive between area notifications.
    intro.Finish(player,nonceA);
    Tick();
    Assert(players.Find(roomA,w.Owner)==null,"Commit during area transition");
    w.Actual=w.Assigned;
    Tick();
    Assert(players.Find(roomA,w.Owner)?.Actor=="Knight","Creator confirmation");
    w.Body.Snapshot="Knight with sword";
    w.Cell="L_AnvilWorld";
    w.Body.Combat=true;
    Call("leave",new {ticket=visitA},true);
    Assert(first.State(player).Ready && w.Assigned!=w.Main,"Combat blocked exit");
    w.Body.Combat=false;
    w.Body.FailCapture=true;
    w.Now+=2000;
    Tick();
    Call("leave",new {ticket=visitA},true);
    Assert(w.Assigned!=w.Main && w.Body.Snapshot=="Knight with sword","Failed save discarded a live character");
    w.Body.FailCapture=false;
    RoomQuests.Escaped.Add((roomA,w.Owner));
    Leave(visitA);
    Assert(players.Find(roomA,w.Owner)?.Actor=="Knight with sword","Final capture on leave");
    Console.WriteLine("PASS arrival gates, prison, creator and save before lobby");

    var b=Call("create",new {name="B",capacity=2});
    var roomB=b.GetProperty("id").GetGuid();
    var visitB=b.GetProperty("ticket").GetGuid();
    RoomQuests.Checkpoints.Add(roomB);
    Arrive("ImperialDungeon01");
    Assert(!first.State(player).Ready && intro.Requests.Count==1,"Wrong checkpoint area");
    w.Cell="ImperialSewers03";
    Tick();
    var (nonceB,opening)=intro.Requests.Last();
    Assert(nonceB!=nonceA && !opening && w.Body.Snapshot=="Seed","Sewer creator");
    w.Body.Snapshot="Mage";
    intro.Finish(player,nonceA);
    Tick();
    Assert(players.Find(roomB,w.Owner)==null,"Stale creator reply saved another world");
    intro.Finish(player,nonceB);
    Tick();
    Leave(visitB);
    Assert(players.Find(roomB,w.Owner)?.Actor=="Mage","Second character saved");
    var again=Call("resume",new {id=roomA});
    Assert(spawns.Target?.Area.ToManaged()=="L_AnvilWorld","Escaped character spawn");
    Arrive("L_AnvilWorld");
    Assert(first.State(player).Ready && w.Body.Snapshot=="Knight with sword" && intro.Requests.Count==2,
        "A to B to A must resume A without another creator");
    Console.WriteLine("PASS separate characters, stale creator replies, checkpoint and return to A");

    w.Body.Snapshot="Knight at logout";
    w.Now+=2000;
    Tick();
    w.Body.FailCapture=true;
    lobby.Disconnect(player);
    w.Body.FailCapture=false;
    Assert(players.Find(roomA,w.Owner)?.Actor=="Knight at logout","Fallback snapshot on lost body");
    first.Dispose();
    w.Actual=w.Assigned=w.Main;
    using var restarted=Service();
    lobby=new(dir.FullName,w,restarted);
    lobby.Load();
    restarted.Joined(player);
    Assert(w.Body.Snapshot=="Seed","Old character visible in lobby after reconnect");
    w.FailMove=true;
    Call("resume",new {id=roomA},true);
    Assert(!restarted.State(player).Ready && w.Body.Snapshot=="Seed" && spawns.Target==null,
        "Failed transfer leaked a character or spawn in the lobby");
    w.FailMove=false;
    Call("resume",new {id=roomA});
    Arrive("L_AnvilWorld");
    Assert(restarted.State(player).Ready && w.Body.Snapshot=="Knight at logout" && intro.Requests.Count==2,
        "Resume after restart and failed move");
    lobby.Disconnect(player);
    Console.WriteLine("PASS disconnected capture fallback, failed move and restart");

    w.Actual=w.Assigned=w.Main;
    var path=Path.Combine("room-characters",roomB.ToString("N"),w.Owner.ToString("N")+".json");
    var invalid=File.ReadAllText(path).Replace(roomB.ToString(),roomA.ToString());
    File.WriteAllText(path,invalid);
    Call("resume",new {id=roomB},true);
    Assert(w.Assigned==w.Main && File.ReadAllText(path)==invalid,"Invalid profile changed");
    File.WriteAllText(path,"{");
    Call("resume",new {id=roomB},true);
    Assert(w.Assigned==w.Main && File.ReadAllText(path)=="{","Broken profile overwritten");
    Assert(players.Find(roomA,w.Owner)?.Actor=="Knight at logout","Damage crossed rooms");
    Console.WriteLine("PASS malformed and misdirected profile refusal");
}
finally
{
    Environment.CurrentDirectory=cwd;
    dir.Delete(recursive:true);
}

static void Assert(bool valid,string message)
{
    if (!valid) throw new InvalidOperationException(message);
}
