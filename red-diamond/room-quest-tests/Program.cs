using System.Text.Json;
using CoopQuestSync.Server;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Serverside.Items;
using RedDiamond.Coop.Server;

var map = TokenMap.LoadEmbedded();
const uint slot = 0x0D000000;
const uint amulet = 0x250A0;
uint Token(string name,int stage) => map.TryGetToken(new(name,stage),out var local)
    ? slot | local : throw new Exception(name);
uint beacon = slot | map.BeaconLocalId, intro = slot | map.IntroLocalId;
uint prison = slot | map.StartPrisonLocalId, done = slot | map.StartDoneLocalId;
uint seq = slot | map.SeqLocalId, ack = slot | map.AckLocalId, busy = slot | map.BusyLocalId;
uint exit = Token("MQ01",88), live = Token("MQ02",25), delivered = Token("MQ02",50);
uint items = slot | map.AllowLocalIds["items"], ranks = slot | map.AllowLocalIds["ranks"];
var a=Guid.NewGuid(); var b=Guid.NewGuid(); var alice=Guid.NewGuid(); var bob=Guid.NewGuid();
var root = Directory.CreateTempSubdirectory("rd-room-quest-test-").FullName;
var inventory = new Inventories();
long now = 100;
RoomQuests Load() => new(root,inventory) { Now = () => now };
var q = Load();
int passed = 0;
void Check(bool ok,string label)
{
    if (!ok) throw new Exception(label);
    passed++;
}
MainCharacter Create(int id)
{
    var body = new MainCharacter(id);
    body.Items[beacon] = 1;
    body.Items[intro] = 1;
    return body;
}
void Begin(Guid room,Guid account,MainCharacter body)
{
    q.Enter(room,account,body);
    Check(!q.Prepare(room,account,body,true),"wait for switches");
    Check(!q.Prepare(room,account,body,true),"one intro sample is not conclusive");
    now+=900;
    Check(q.Prepare(room,account,body,true) && !q.NeedsCheckpoint(room,account),"prison ready");
    Check(!body.Items.ContainsKey(prison) && !body.Items.ContainsKey(slot|map.StartOfferLocalId),"no skip on new prison");
}
void Escape(Guid room,Guid account,MainCharacter body)
{
    body.Items.Remove(intro);
    body.Items[exit] = 1;
    q.Tick(room,account,body);
    Check(body.Items.ContainsKey(seq) && q.HasEscaped(room,account),"handshake requires exit");
    body.Items[ack] = 1;
    q.Tick(room,account,body);
    now += 8100;
    q.Tick(room,account,body);
}
try
{
    var x=Create(1); var y=Create(2); var z=Create(3);
    var cara=Guid.NewGuid();
    Begin(a,alice,x); Begin(a,bob,y); Begin(b,cara,z);
    q.Tick(a,alice,x);
    Check(!q.Escaped(a) && !x.Items.ContainsKey(seq),"tutorial holds publication");
    Escape(a,alice,x);
    Check(!q.Escaped(b) && !q.HasEscaped(a,bob),"private tutorial");
    Escape(a,bob,y); Escape(b,cara,z);
    x.Items[live] = 1;
    q.Tick(a,alice,x);
    q.Tick(b,cara,z);
    Check(!z.Items.ContainsKey(live),"other room did not receive stage");
    y.InDialogue=true; q.Tick(a,bob,y); y.InDialogue=false;
    y.InCombat=true; q.Tick(a,bob,y); y.InCombat=false;
    Check(!y.Items.ContainsKey(live),"wait through dialogue and combat");
    q.Tick(a,bob,y);
    Check(y.Items.ContainsKey(items) && !y.Items.ContainsKey(live),"live effects before stage");
    q.Tick(a,bob,y);
    Check(y.Items.GetValueOrDefault(live)==1,"same-room stage delivered");
    y.Items[busy]=1; now+=12000; q.Tick(a,bob,y);
    Check(y.Items.ContainsKey(items),"never timeout over busy");
    y.Items.Remove(busy); q.Tick(a,bob,y);
    Check(!y.Items.ContainsKey(items) && y.Items[live]==1,"end live permissions, no duplicate");
    var late=Create(4); var dan=Guid.NewGuid();
    q.Enter(a,dan,late); q.Prepare(a,dan,late,true); q.Prepare(a,dan,late,true); now+=900; q.Prepare(a,dan,late,true);
    Check(q.NeedsCheckpoint(a,dan) && late.Items.ContainsKey(prison) && !late.Items.ContainsKey(live),"late checkpoint held");
    late.Items[done]=1;
    Check(q.Prepare(a,dan,late,true) && late.Items[amulet]==1,"checkpoint amulet before delivery");
    Check(q.Prepare(a,dan,late,true) && late.Items[amulet]==1,"checkpoint idempotent");
    late.Items.Remove(intro); late.Items[exit]=1; q.Tick(a,dan,late);
    Check(late.Items.ContainsKey(live) && !late.Items.ContainsKey(items) && late.Items.ContainsKey(ranks),"protected catch-up");
    x.Items[delivered]=1; q.Tick(a,alice,x);
    var e=Guid.NewGuid(); var after=Create(5);
    q.Enter(a,e,after); q.Prepare(a,e,after,true); q.Prepare(a,e,after,true); now+=900; q.Prepare(a,e,after,true); after.Items[done]=1;
    Check(q.Prepare(a,e,after,true) && !after.Items.ContainsKey(amulet),"no amulet after Jauffre");
    q.Exit(a,alice);
    x.Items[0x0CC06375]=1;
    x.Items[0x0EC06375]=1;
    x.Items[0x00000001]=1;
    q.ResetForTransfer(x);
    Check(x.Items.Count==4 && x.Items.ContainsKey(beacon) && !x.Items.ContainsKey(exit),"remove only ESP slot");
    q.Enter(b,alice,x);
    Check(!q.HasEscaped(b,alice),"same account has independent character");
    q.Tick(a,alice,x); q.Exit(a,alice);
    Check(!x.Items.ContainsKey(live),"stale calls do not cross rooms");
    q.Exit(b,alice);
    q = Load();
    Check(q.Escaped(a) && q.HasEscaped(a,alice) && !q.HasEscaped(b,alice),"durable personal gate");
    var back=Create(6);
    back.Items[items]=1;
    back.Items[ack]=9;
    q.Enter(a,alice,back);
    inventory.BlockRemoval=true;
    Check(!q.Prepare(a,alice,back,false) && !back.Items.ContainsKey(seq),"refused cleanup blocks handshake");
    inventory.BlockRemoval=false;
    q.Prepare(a,alice,back,false); q.Prepare(a,alice,back,false);
    Check(back.Items.ContainsKey(exit) && !back.Items.ContainsKey(prison),"restore personal marker");
    back.Items.Remove(intro);
    Check(q.Prepare(a,alice,back,false) && !q.NeedsCheckpoint(a,alice),"returning player skips start");
    q.Tick(a,alice,back);
    Check(back.Items.ContainsKey(delivered) && !back.Items.ContainsKey(items),"historical replay cannot grant items");
    now+=100000; q.Tick(a,alice,back);
    Check(back.Items[seq]==2 && !back.Items.ContainsKey(items),"stale ack cannot allow live effects");
    var mismatch=Create(7);
    mismatch.Items[0x0E000000|map.BeaconLocalId]=1;
    try { _=RoomQuests.Filter(mismatch); throw new Exception("unexpected ESP slot accepted"); }
    catch (InvalidDataException) { passed++; }
    var noBeacon = new MainCharacter(8);
    Check(RoomQuests.Filter(noBeacon)(exit) && !RoomQuests.Filter(noBeacon)(exit-0x01000000),"fallback slot excludes DLC");
    var blocked=Create(9);
    var guest=Guid.NewGuid();
    q.Enter(a,guest,blocked);
    q.Prepare(a,guest,blocked,true);
    q.Prepare(a,guest,blocked,true);
    blocked.Items[intro]=2;
    now+=900;
    Check(!q.Prepare(a,guest,blocked,true) && !blocked.Items.ContainsKey(prison) &&
        !blocked.Items.ContainsKey(slot|map.StartOfferLocalId),"no native popup under lobby");
    now+=45000;
    try { q.Prepare(a,guest,blocked,true); throw new Exception("invalid intro not bounded"); }
    catch(InvalidOperationException) { passed++; }
    q.Exit(a,guest);
    var freshRoom=Guid.NewGuid();
    q.ResetForTransfer(blocked);
    Check(!blocked.Items.ContainsKey(intro) && blocked.Items.ContainsKey(beacon),"intro count discarded on transfer");
    q.Enter(freshRoom,guest,blocked);
    q.Prepare(freshRoom,guest,blocked,true);
    Check(!q.Prepare(freshRoom,guest,blocked,true),"wait for ESP to establish current intro");
    blocked.Items[intro]=1;
    q.Prepare(freshRoom,guest,blocked,true);
    blocked.Items[exit]=1; blocked.Items[live]=1; blocked.Items[done]=1;
    now+=1000;
    Check(!q.Prepare(freshRoom,guest,blocked,true) && !blocked.Items.ContainsKey(exit)
        && !blocked.Items.ContainsKey(live) && !blocked.Items.ContainsKey(done),"delayed stale markers cleared");
    q.Prepare(freshRoom,guest,blocked,true);
    now+=900;
    Check(q.Prepare(freshRoom,guest,blocked,true) && !q.HasEscaped(freshRoom,guest),"clean prison after delayed previous-room tokens");
    blocked.Items[live]=1;
    Escape(freshRoom,guest,blocked);
    var cleanPath=Path.Combine(root,"room-quests",freshRoom.ToString("N")+".json");
    using (var doc=JsonDocument.Parse(File.ReadAllText(cleanPath)))
        Check(doc.RootElement.GetProperty("shared").GetArrayLength()==0,"untrusted stages quarantined");
    string journal=Path.Combine(root,"room-quests",a.ToString("N")+".json");
    File.Copy(journal,Path.Combine(root,"room-quests",b.ToString("N")+".json"),true);
    q=Load();
    try { q.Escaped(b); throw new Exception("wrong journal accepted"); }
    catch(InvalidDataException) { passed++; }
    File.WriteAllText(journal,"{}");
    try { q.Escaped(a); throw new Exception("invalid journal accepted"); }
    catch(InvalidDataException) { passed++; }
    Console.WriteLine($"PASS {passed} dimension quest checks using {map.Quests.Count} embedded quests.");
}
finally { Directory.Delete(root,true); }
