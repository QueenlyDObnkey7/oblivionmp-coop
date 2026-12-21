// Stand-ins for the engine and its character/quest adapters. The actual room
// coordinator, transfer state machine, profile validation and file IO are linked.
using System.Numerics;
using ReadyM.Api.Idents;
using OblivionMP.SDK.Common.Archetypes;

namespace Microsoft.Extensions.Logging
{
    sealed class ILogger
    {
        public void LogInformation(string message) { }
        public void LogWarning(Exception e, string message) { }
        public void LogError(Exception e, string message, params object[] args) { }
    }
}
namespace ReadyM.Api.Idents
{
    readonly record struct PlayerId(int Value);
    readonly record struct DimensionId(int Value);
    readonly record struct AreaId(string Value)
    {
        public static AreaId Invalid => default;
        public string ToManaged() => Value;
    }
    readonly record struct FullAreaId(AreaId Area);
}
namespace OblivionMP.SDK.Common
{
    readonly record struct SpawnPoint(AreaId Area, Vector3 Position, float Yaw);
}
namespace OblivionMP.SDK.Common.Archetypes
{
    sealed class Body
    {
        public string Snapshot = "Seed";
        public bool Combat;
        public bool FailCapture;
    }
    readonly record struct MainCharacter(Body Data)
    {
        public int Hp => 100;
        public DimensionId Race => new(1);
        public bool IsDead => false;
        public bool InCombat => Data.Combat;
        public Vector3 Position => new(10,20,30);
        public float Rotation => 1.5f;
    }
}
namespace OblivionMP.SDK.Serverside.Items { sealed class Inventories; }
namespace OblivionMP.SDK.Serverside.World
{
    using OblivionMP.SDK.Common;
    sealed class SpawnPoints
    {
        public SpawnPoint? Target;
        public void Set(MainCharacter body, SpawnPoint? point) => Target = point;
        public void Activate(MainCharacter body) { }
    }
}
namespace RedDiamond.Coop.Server
{
    sealed class CampaignService
    {
        public sealed class World : ICampaignWorld<PlayerId,DimensionId>
        {
            public long Now { get; set; } = 100;
            public DimensionId Main => default;
            public Guid Owner = Guid.NewGuid();
            public Body Body = new();
            public DimensionId Assigned, Actual;
            public string Cell = "ImperialDungeon01";
            public bool FailMove;
            private readonly Dictionary<Guid,DimensionId> dimensions = [];
            public Guid? Account(PlayerId player) => Owner;
            public DimensionId Resolve(Guid room) => dimensions.TryGetValue(room,out var id)
                ? id : dimensions[room] = new(dimensions.Count+1);
            public void Move(PlayerId player, DimensionId target)
            {
                if (FailMove) throw new InvalidOperationException();
                Assigned = target;
            }
            public bool Present(PlayerId player,DimensionId target) => Actual == target && Assigned == target;
            public bool Located(PlayerId player, DimensionId target, out MainCharacter body, out FullAreaId actual)
            {
                body = new(Body);
                actual = new(new(Cell));
                return Present(player,target);
            }
            public string? Area(PlayerId player, DimensionId target) => Present(player,target) ? Cell : null;
            public CampPoint? Standing(PlayerId player, DimensionId target) => null;
            public void Travel(PlayerId player, DimensionId target, CampPoint spot) => throw new NotSupportedException();
        }
    }
    sealed class RoomIntroRpc
    {
        public event Action<PlayerId,string>? Finished;
        public readonly List<(string Ticket,bool Prison)> Requests = [];
        public void Begin(PlayerId player,string ticket,bool prison) => Requests.Add((ticket,prison));
        public void Finish(PlayerId player,string ticket) => Finished?.Invoke(player,ticket);
        public void Cancel(PlayerId player,string ticket) { }
    }
    static class RoomCharacter
    {
        public static string Capture(MainCharacter body, bool filter) => body.Data.FailCapture
            ? throw new InvalidDataException() : body.Data.Snapshot;
        public static bool Matches(MainCharacter body,string state,bool filter) => body.Data.Snapshot == state;
        public static void Restore(MainCharacter body,string state,bool filter) => body.Data.Snapshot = state;
    }
    sealed class RoomQuests
    {
        public RoomQuests(string root, OblivionMP.SDK.Serverside.Items.Inventories items) { }
        public static readonly HashSet<Guid> Checkpoints = [];
        public static readonly HashSet<(Guid,Guid)> Escaped = [];
        public static bool Filter(MainCharacter body) => true;
        public bool HasEscaped(Guid room,Guid account) => Escaped.Contains((room,account));
        public bool NeedsCheckpoint(Guid room,Guid account) => Checkpoints.Contains(room);
        public void ResetForTransfer(MainCharacter body) { }
        public void Enter(Guid room,Guid account,MainCharacter body) { }
        public bool Prepare(Guid room,Guid account,MainCharacter body,bool fresh) => true;
        public void Tick(Guid room,Guid account,MainCharacter body) { }
        public void Exit(Guid room,Guid account) { }
    }
}
