// Offline stand-ins for the ReadyM SDK, the game and the ESP. No real player data.
using ReadyM.Api.Idents;
using OblivionMP.SDK.Common.Archetypes;
namespace ReadyM.SDK.Attributes { class ServiceAttribute : Attribute {} }
namespace Microsoft.Extensions.Logging
{
    public class ILogger
    {
        public void LogInformation(string message, params object?[] data) {}
        public void LogWarning(string message, params object?[] data) {}
    }
}
namespace OblivionMP.SDK
{
    public class IPlayers { public MainCharacter? LocalMainCharacter {get;set;} }
    public class IInput
    {
        public bool Ready;
        public bool CanApplyInput() => Ready;
        public Action? Enter;
        private sealed class Binding(IInput owner):IDisposable { public void Dispose()=>owner.Enter=null; }
        public IDisposable RegisterKeyBind(OblivionMpCSharpMod.Input.Key key,Action press,OblivionMpCSharpMod.Input.KeySource source)
        {
            if(Enter!=null) throw new Exception("Duplicate binding");
            Enter=press;
            return new Binding(this);
        }
    }
    public class IUserInterface
    {
        public bool Open;
        public bool IsCharacterCreatorOpen()=>Open;
        public void ShowMessage(string text, MessagePosition pos, float duration) {}
    }
    public enum MessagePosition {Center}
}
namespace OblivionMP.SDK.Archetypes.Extensions { }
namespace OblivionMpCSharpMod.Input { public enum Key {RETURN} public enum KeySource {Polled} }
namespace OblivionMpCSharpMod { public static class Time { public const float DeltaTime = .125f; } }
namespace CoopQuestSync.Client
{
    internal static class Environment {public static long TickCount64;}
    public static class OpeningFilm
    {
        public static bool Finished, Playing, Available=true;
        public static int Begins, Stops;
        public static bool Begin(){ Begins++;return Available; }
        public static void Stop()=>Stops++;
    }
    public partial class CharacterMenus
    {
        public void Tick(int n=1){for (int i=0;i<n;i++){ Environment.TickCount64+=125; Update(); }}
        public void End()=>Stop();
    }
}
namespace OblivionMp.ChatMod.Common {public enum ChatLineKind {System}}
namespace OblivionMp.ChatMod.Serverside
{
    public class IChat {public void SendTo(PlayerId p,string s,Common.ChatLineKind k){}}
}
namespace OblivionMP.SDK.Common.Archetypes
{
    public class MainCharacter
    {
        public bool IsValid=true,IsDead;
        public int Level=1;
        public PlayerId PlayerId=new(1);
        public string Sequence="";
        public void OpenCharacterCreator()=>Sequence+="R";
        public void OpenClassMenu()=>Sequence+="C";
        public void OpenBirthSignMenu()=>Sequence+="B";
        public T As<T>() where T:new()=>new();
    }
}
namespace OblivionMP.SDK.Common.Archetypes.Mixins {public class Equipment{}}
namespace OblivionMP.SDK.Serverside.Items
{
    public class Inventories
    {
        public List<uint> Items=[];
        public void Add(Common.Archetypes.Mixins.Equipment p, ReadyM.Relay.Common.Oblivion.ECS.Values.InventoryEntry e)=>Items.Add(e.Form.Value & 0xffffff);
    }
}
namespace ReadyM.Api.Idents { public record struct PlayerId(int Id); }
namespace ReadyM.Relay.Common.Oblivion { public record struct FormId(uint Value); }
namespace ReadyM.Relay.Common.Oblivion.ECS.Values { public record struct InventoryEntry(FormId Form,int Count,int Worn); }
namespace ReadyM.SDK.Server.Entities
{
    public class IEntities
    {
        public MainCharacter Me=new();
        public IEnumerable<T> Query<T>() {yield return (T)(object)Me;}
    }
}
namespace CoopQuestSync.Server
{
    public class CoopRpc
    {
        public event Action<PlayerId,string>? CreationFinished;
        public List<(string ticket,bool prison)> Prompts=[];
        public void SendCampaignCreation(PlayerId p,string token,bool prison)=>Prompts.Add((token,prison));
        public void Complete(PlayerId p,string token)=>CreationFinished?.Invoke(p,token);
        public void SendMakeCharacter(PlayerId p)=>throw new Exception("Legacy creator");
        public void SendChooseRace(PlayerId p)=>throw new Exception("Legacy choice");
    }
    public class QuestSyncConfig {public bool NativeCampaign=true;public string StarterKitItems=""; }
    public record struct QuestStage(string Quest,int Stage);
    public class TokenMap {public uint IntroLocalId=1,StartOfferLocalId=2,StartPrisonLocalId=3,StartDoneLocalId=4,StartKitLocalId=5;}
    public static class GameData {public static string AreaKey(string s)=>s;}
    public class FreshCharacter
    {
        public static readonly (string Area,int N) SewerExit=("L_PersistentDungeon-272F2",0);
        public static TimeSpan ArriveSettle,TravelTimeout;
    }
    public class QuestTokenSync
    {
        public class PlayerView
        {
            public bool InDialogue,StartedFresh,SkipItemDiff,CatchingUp,Fresh=true;
            public int Intro=1;
            public string? Area="L_PersistentDungeon-1FBB9";
            public uint? ModIndex=14;
            public Phase Phase=Phase.Ready;
            public Dictionary<uint,int> Own=[],Previous=[];
            public HashSet<QuestStage> Stages=[];
        }
        public enum Phase{Ready,Handshake}
        public class Options{public string NewStart="ask",PrisonStart="fresh"; public bool StarterKit=true,TakeSpareAmulets=true;}
        public Options Settings=new();
        public TokenMap Map=new();
        public Dictionary<PlayerId,PlayerView> Players=[];
        public Dictionary<string,List<int>> Shared=[];
        public bool SewersLeft;
        public event Action? Passed;
        public void Pass()=>Passed?.Invoke();
        public void CharacterSetUp(PlayerId id,bool done){ Players[id].Fresh=false; Players[id].StartedFresh=done; }
        public string Nickname(PlayerId id)=>"Player";
        public void MarkDirty(){}
        public void Take(MainCharacter m,uint form,int n) => m.Sequence+="T";
    }
    public partial class NewStart {public void Begin()=>Start();public void End()=>Stop();}
}
