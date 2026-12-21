using System.Text.Json;
using LiteNetLib.Utils;
using ReadyM.Relay.Common.Oblivion;
using ReadyM.Relay.Common.Oblivion.ECS.Values;
using static RedDiamond.Coop.Server.RoomCharacter;

int checks = 0;
void Test(bool ok,string label)
{
    if (!ok) throw new Exception(label);
    checks++;
}
void Refuse(Action action,string label)
{
    try { action(); }
    catch (Exception ex) when (ex is InvalidDataException or JsonException or ArgumentException)
    {
        checks++;
        return;
    }
    throw new Exception(label);
}
static bool Token(uint form) => form == 0x0E000123;
Word path = new("/Actor/Default",false);
Word empty = new("",false);
var identity = new Identity(7,new Word("Étoile",true),0x1234,true,0x4567,0x8910);
var look = new Look(CharacterSex.Female,path,path,path,path,path,path,path,empty,empty,21,2,3,4,-1,-1,
    [new(new("Eye height",false),.15f)], [new(new("Freckles",false),.85f)],
    [new(path,new(.5f,.6f,.8f,1))], [new(new("Jaw",false),.05f)], [new(path,path)],
    new() { [2] = new(1,0,.2f,1) });
var stats = new Progress(4,3.125f,51,26,128,100,99,210,
    new(){[2]=75.5f},new(){[7]=-15},new(){[11]=100});
var first = new Stack(1,2,0,-1,-1,0);
var second = new Stack(1,1,1,0.7f,19.25f,123);
var owner = new Image(1,identity,look,stats,[first,second],true,20,false,
    [new(50,new("Prison",false),path,10,QuestPhase.Active,default)],new(){ [1]=new(18,1) });
var json = Encode(owner,Token);
var save = Decode(json,Token);
Test(Encode(save,Token)==json, "canonical round trip");
Test(Same(owner,save), "identity, look and items");
Test(save.Identity.Name.Long().ToManaged()=="Étoile", "wide native identity");
Test(save.Journal![0].Name.Short().ToManaged()=="Prison", "short native journal name");
Test(save.Items[1].Health==.7f && save.Items[1].Worn==1 && save.Items[1].Poison==123 && save.Items[1].Charge==19.25f,"item instance");
Test(save.Stats.Skills[2]==75.5f && save.Stats.Social[11]==100 && save.Stats.Effects[7]==-15,"attributes");
Test(save.Appearance.HairColors[2].Z==.2f && save.Appearance.Skin[0].Value==.85f,"hair and complexion");
Test(Same(owner,save with { Items=[second,first] }),"order-independent pack");
Test(!Same(owner,save with { Items=[second,second] }),"duplicates");
Test(!Same(owner,save with { Items=[first,second with { Worn=0 }] }),"unequipped");
Test(!Same(owner,save with { Identity=identity with { Birthsign=13 } }),"birthsign");
Test(!Same(owner,save with { Identity=identity with { Race=12 } }),"race");
Test(!Same(owner,save with { Appearance=look with { HairColors=[] } }),"hair tint");
Test(!Same(owner,save with { Appearance=look with { Morphs=[] } }),"face morph");
Test(!Same(owner,save with { Arrows=21 }),"quiver");
Test(!Same(owner,save with { Stats=stats with { Level=3 } }),"level");
Test(Same(owner,save with { Stats=stats with { Hp=52 } }),"live health");
Test(Applied(owner,save),"synchronous full readback");
Test(!Applied(owner,save with { Stats=stats with { Hp=52 } }),"missed health write");
Test(!Applied(owner,save with { Stats=stats with { Skills=[] } }),"missed skill write");
Test(!Applied(owner,save with { Prices=null }),"missing value projection");
Test(!Applied(owner,save with { Journal=[] }),"missed quest projection");
Test(!Applied(owner,save with { ServerSeeded=true }),"missed seed flag");
Test(new Word(default(ReadyM.Native.Container.NativeString256)).Long().ToManaged()=="", "empty native field");
var seed = owner with { Items=[], Journal=null, Prices=null };
Test(Same(seed,Decode(Encode(seed,Token),Token)), "seed with optional projections absent");
Refuse(()=>Decode(json[..^5],Token),"incomplete");
Refuse(()=>Decode(json.Replace("\"Version\":1","\"Version\":2"),Token),"wrong schema");
Refuse(()=>Decode(json.Replace("\"Version\":1","\"Version\":1,\"Version\":1"),Token),"duplicate key");
Refuse(()=>Decode(json.Replace("\"Level\":4","\"Level\":65536"),Token), "invalid level");
Refuse(()=>Decode(json.Replace("\"Class\":17767,",""),Token),"missing class");
Refuse(()=>Decode(json.Replace("\"Count\":2,",""),Token),"missing stack count");
Refuse(()=>Decode(json.Replace(",\"Poison\":123",""),Token),"missing poison");
Refuse(()=>Decode(json.Replace("\"Worn\":1,",""),Token),"missing equip byte");
Refuse(()=>Encode(owner with { Identity=identity with { Name=new(new string('a',256),false) } },Token),"oversized name");
Refuse(()=>Encode(owner with { Items=[first with { Count=0 }] },Token),"empty stack");
Refuse(()=>Encode(owner with { Items=[first with { Form=0x0E000123 }] },Token),"reserved token");
Refuse(()=>Encode(owner with { Appearance=look with { Morphs=[look.Morphs[0],look.Morphs[0]] } },Token),"duplicate morph");
// Use the SDK's own wire reader to model a zero static ID with a non-empty
// network reference. No private fields, game entities or live session are needed.
var net = new NetworkFormId();
var writer = new NetDataWriter();
net.Serialize(writer);
var encoded = writer.CopyData();
encoded[^1] = 1;
net.Deserialize(new NetDataReader(encoded));
Test(net.FormId.Value == 0 && !net.Equals(default(NetworkFormId)), "dynamic form fixture");
var weapon = new InventoryEntry(new FormId(19),1,1);
Test(StoredItem(weapon).Poison == 0, "unpoisoned weapon");
weapon.Poison = new FormId(823);
Test(StoredItem(weapon).Poison == 823, "static poison");
weapon.Poison = net;
Refuse(()=>StoredItem(weapon),"dynamic poison");
Refuse(()=>StoredItem(new InventoryEntry(net,1,0)),"dynamic base item");
Refuse(()=>StoredForm(net),"dynamic character base");
Console.WriteLine($"PASS {checks} character snapshot codec checks.");
