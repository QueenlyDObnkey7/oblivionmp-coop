// In-memory inventory for exercising the production quest coordinator without a running client.
global using ReadyM.Api.Idents;
global using ReadyM.Relay.Common.Oblivion;
global using ReadyM.Relay.Common.Oblivion.Rpc;
global using OblivionMP.SDK.Common.Archetypes.Mixins;

namespace ReadyM.Api.Idents { public readonly record struct PlayerId(int Value); }
namespace ReadyM.Relay.Common.Oblivion.ECS.Values { }
namespace ReadyM.Relay.Common.Oblivion
{
    public readonly record struct Form(uint FormId);
    public readonly record struct FormId(uint Value);
    public readonly record struct InventoryEntry(Form FormId, int Count)
    {
        public const int NoInstanceOverride = -1;
        public InventoryEntry(FormId id,int count,int _) : this(new Form(id.Value),count) { }
    }
}
namespace ReadyM.Relay.Common.Oblivion.Rpc
{
    internal struct ItemStackData { internal FormId BaseId; internal int Count,Durability,Charge; }
}
namespace OblivionMP.SDK.Common.Archetypes.Mixins
{
    internal sealed class Equipment : Dictionary<uint,int> { }
}
namespace OblivionMP.SDK.Common.Archetypes
{
    internal sealed class MainCharacter(int id)
    {
        internal PlayerId PlayerId => new(id);
        internal bool IsDead { get; set; }
        internal bool InDialogue { get; set; }
        internal bool InCombat { get; set; }
        internal readonly Equipment Items = new();
        internal int ItemsCount => Items.Count;
        internal InventoryEntry GetItems(int i) =>
            new(new Form(Items.Keys.ElementAt(i)),Items.Values.ElementAt(i));
        internal T As<T>() => (T)(object)Items;
    }
}
namespace OblivionMP.SDK.Serverside.Items
{
    internal sealed class Inventories
    {
        internal bool BlockRemoval;
        internal void Add(Equipment inventory, InventoryEntry entry) =>
            inventory[entry.FormId.FormId] = inventory.GetValueOrDefault(entry.FormId.FormId)+entry.Count;
        internal bool TryTake(Equipment inventory, ItemStackData stack)
        {
            if (BlockRemoval || inventory.GetValueOrDefault(stack.BaseId.Value) < stack.Count) return false;
            inventory[stack.BaseId.Value] -= stack.Count;
            if (inventory[stack.BaseId.Value] == 0) inventory.Remove(stack.BaseId.Value);
            return true;
        }
    }
}
