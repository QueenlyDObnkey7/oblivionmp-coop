using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Common.Archetypes.Mixins;
using ReadyM.Native.Container;
using ReadyM.Relay.Common.Oblivion;
using ReadyM.Relay.Common.Oblivion.ECS.Components;
using ReadyM.Relay.Common.Oblivion.ECS.Values;
using ReadyM.SDK.Entities;
namespace RedDiamond.Coop.Server;

// A detached image of one ReadyM 1.3 actor. No entity handles, native collection
// pointers, network IDs, cells, timers or client motion survive a world transfer.
// Journal is a projection. The ESP stage history belongs to the room coordinator.
internal static class RoomCharacter
{
    private const int Schema = 1;
    private const int Limit = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        MaxDepth = 12
    };

    // Preserve the engine's narrow/wide representation even for ASCII names.
    [method: JsonConstructor]
    internal readonly record struct Word(string Text, bool Wide)
    {
        internal Word(NativeString256 value) : this(value.ToManaged(), value.IsWide) { }
        internal Word(NativeString64 value) : this(value.ToManaged(), value.IsWide) { }
        internal void Check(int capacity = NativeString256.Capacity)
        {
            if (Text == null || Text.Length > capacity / (Wide ? 2 : 1) || Text.Contains('\0'))
                throw new InvalidDataException("Invalid character string.");
        }
        internal NativeString256 Long()
        {
            Check();
            var s = new NativeString256(Text, Wide);
            if (s.ToManaged() != Text) throw new InvalidDataException("Lossy character string.");
            return s;
        }
        internal NativeString64 Short()
        {
            Check(NativeString64.Capacity);
            var s = new NativeString64(Text, Wide);
            if (s.ToManaged() != Text) throw new InvalidDataException("Lossy journal string.");
            return s;
        }
    }

    [method: JsonConstructor]
    internal readonly record struct Color(float X,float Y,float Z,float W)
    {
        internal Color(Vector4 v) : this(v.X,v.Y,v.Z,v.W) { }
        internal Vector4 Value() => new(X,Y,Z,W);
    }
    [method: JsonConstructor]
    internal readonly record struct Pair<T>(Word Key,T Value);
    [method: JsonConstructor]
    internal readonly record struct Stack(uint Form,int Count,byte Worn,float Health,float Charge,uint Poison);
    [method: JsonConstructor]
    internal readonly record struct Quest(uint Id,Word Name,Word StageText,byte Stage, QuestPhase Phase, AudienceKind Audience);
    [method: JsonConstructor]
    internal readonly record struct Price(int Value,byte Computed);
    internal sealed record Identity(uint Base, Word Name,uint Race,bool Female,uint Class,uint Birthsign);
    internal sealed record Look(
        CharacterSex Sex, Word RacePath, Word Eye, Word MorphSource, Word FaceMesh, Word SkinDefinitions,
        Word Hair, Word Brows, Word Mustache, Word Beard, int Age, int EyeIndex, int HairIndex, int BrowsIndex,
        int MustacheIndex, int BeardIndex, Pair<float>[] Morphs, Pair<float>[] Skin, Pair<Color>[] Colors,
        Pair<float>[] Bones, Pair<Word>[] Materials, SortedDictionary<byte,Color> HairColors);
    internal sealed record Progress(
        ushort Level, float Experience, float Hp, float Magicka, float Fatigue,
        float MaxHp, float MaxMagicka, float MaxFatigue, SortedDictionary<byte,float> Skills,
        SortedDictionary<byte,float> Effects, SortedDictionary<byte,float> Social);
    internal sealed record Image(int Version,Identity Identity,Look Appearance,Progress Stats,
        Stack[] Items,bool HasQuiver,int Arrows, bool ServerSeeded,Quest[]? Journal,SortedDictionary<uint,Price>? Prices);

    private static Pair<T>[] Ordered<T>(List<Pair<T>> pairs) =>
        pairs.OrderBy(p => p.Key.Text,StringComparer.Ordinal).ToArray();

    // Zero can mean "no poison" or reference a dynamic form through a live
    // network entity. The latter cannot be resolved in another room.
    internal static uint StoredForm(NetworkFormId source)
    {
        uint form = source.FormId.Value;
        if (form == 0 && !source.Equals(default(NetworkFormId)))
            throw new InvalidDataException("A dynamic form cannot be carried between rooms.");
        return form;
    }

    internal static Stack StoredItem(InventoryEntry entry) => new(StoredForm(entry.FormId),entry.Count,
        entry.Worn,entry.Health,entry.Charge,StoredForm(entry.Poison));

    private static Image Read(MainCharacter body, Func<uint,bool>? exclude)
    {
        if (!body.IsValid) throw new InvalidOperationException("Character unavailable.");
        var handle = EntityHandle.Of(in body);
        var morphs = new List<Pair<float>>();
        var skin = new List<Pair<float>>();
        var colors = new List<Pair<Color>>();
        var bones = new List<Pair<float>>();
        var materials = new List<Pair<Word>>();
        var hair = new SortedDictionary<byte,Color>();
        foreach (var p in body.GetFaceMorph()) morphs.Add(new(new(p.Key),p.Value));
        foreach (var p in body.GetSkinParam()) skin.Add(new(new(p.Key),p.Value));
        foreach (var p in body.GetSkinColor()) colors.Add(new(new(p.Key),new(p.Value)));
        foreach (var p in body.GetBoneScaling()) bones.Add(new(new(p.Key),p.Value));
        foreach (var p in body.GetFaceMatOverride()) materials.Add(new(new(p.Key),new(p.Value)));
        foreach (var p in handle.GetComponent<AppearanceComponent>().GetHairColor()) hair.Add(p.Key,new(p.Value));
        var skills = new SortedDictionary<byte,float>();
        var effects = new SortedDictionary<byte,float>();
        var social = new SortedDictionary<byte,float>();
        foreach (var p in body.GetBaseSkillAttribute()) skills.Add(p.Key,p.Value);
        foreach (var p in body.GetEffectAttribute()) effects.Add(p.Key,p.Value);
        foreach (var p in body.GetSocialAttribute()) social.Add(p.Key,p.Value);
        List<Stack> items = [];
        for (int i=0; i<body.ItemsCount; i++)
        {
            var e = body.GetItems(i);
            uint form = e.FormId.FormId.Value;
            if (exclude?.Invoke(form) != true)
                items.Add(StoredItem(e));
        }
        Quest[]? journal = null;
        if (body.TryAs<Journal>(out var log))
        {
            journal = new Quest[log.QuestsCount];
            for (int i=0; i<journal.Length; i++)
            {
                var q = log.GetQuests(i);
                journal[i] = new(q.QuestId,new(q.Name),new(q.StageText),q.CurrentStage,q.Phase,q.Audience);
            }
        }
        SortedDictionary<uint,Price>? prices = null;
        if (body.TryAs<ItemValuesMixin>(out var values))
        {
            prices = [];
            foreach (var p in values.GetValues())
                if (exclude?.Invoke(p.Key) != true) prices.Add(p.Key,new(p.Value.Value,p.Value.HasComputedValue));
        }
        return new(Schema,
            new(StoredForm(body.BaseId),new(body.Name),body.Race.Value,body.IsFemale,body.Class.Value,body.Birthsign.Value),
            new(body.Sex,new(body.RacePath),new(body.EyeMaterialPath),new(body.FaceMorphsSourcePath),
                new(body.FaceBaseMeshPath),new(body.SkinParameterDefinitionsPath),new(body.HairPath),
                new(body.EyebrowsPath),new(body.MustachePath),new(body.BeardPath),body.SenescenceLevel,
                body.CustomisationEyeMaterialIndex,body.CustomisationHairIndex,body.CustomisationEyebrowsIndex,
                body.CustomisationMustacheIndex,body.CustomisationBeardIndex,
                Ordered(morphs),Ordered(skin),Ordered(colors),Ordered(bones),Ordered(materials),hair),
            new(body.Level,body.LevelExperience,body.Hp,body.Magicka,body.Fatigue,body.HpBase,body.MagickaBase,
                body.FatigueBase,skills,effects,social),items.ToArray(),body.HasQuiver,body.ArrowCount,
            body.IsServerSeeded,journal,prices);
    }

    private static void CheckMap<T>(Pair<T>[] values)
    {
        if (values.Length > 8192) throw new InvalidDataException("Oversized morph map.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in values)
        {
            p.Key.Long();
            if (p.Key.Text.Length == 0 || !keys.Add(p.Key.Text)) throw new InvalidDataException("Invalid morph key.");
        }
    }

    private static void Check(Image data, Func<uint,bool>? exclude)
    {
        if (data.Version != Schema || data.Arrows < 0 || data.Items.Length > 65536 ||
            data.Prices?.Count > 65536 || data.Journal?.Length > 8192 || !Enum.IsDefined(data.Appearance.Sex))
            throw new InvalidDataException("Unsupported character data.");
        var a = data.Appearance;
        foreach (var field in new[] { data.Identity.Name,a.RacePath,a.Eye,a.MorphSource,a.FaceMesh,
            a.SkinDefinitions,a.Hair,a.Brows,a.Mustache,a.Beard }) field.Long();
        CheckMap(a.Morphs);
        CheckMap(a.Skin);
        CheckMap(a.Colors);
        CheckMap(a.Bones);
        CheckMap(a.Materials);
        foreach (var m in a.Materials) m.Value.Long();
        foreach (var e in data.Items)
            if (e.Form == 0 || e.Count <= 0 || !float.IsFinite(e.Health) || !float.IsFinite(e.Charge) ||
                exclude?.Invoke(e.Form) == true)
                throw new InvalidDataException("Invalid inventory entry or reserved form.");
        if (data.Prices != null && data.Prices.Keys.Any(k => exclude?.Invoke(k) == true))
            throw new InvalidDataException("Reserved item value.");
        foreach (var q in data.Journal ?? [])
        {
            if (!Enum.IsDefined(q.Phase) || !Enum.IsDefined(q.Audience)) throw new InvalidDataException("Invalid quest projection.");
            q.Name.Short();
            q.StageText.Long();
        }
    }

    internal static string Encode(Image data, Func<uint,bool>? exclude)
    {
        Check(data,exclude);
        var json = JsonSerializer.Serialize(data,Json);
        if (json.Length > Limit) throw new InvalidDataException("Character exceeds storage limit.");
        return json;
    }

    internal static Image Decode(string json, Func<uint,bool>? exclude)
    {
        if (string.IsNullOrEmpty(json) || json.Length > Limit) throw new InvalidDataException("Invalid character size.");
        var data = JsonSerializer.Deserialize<Image>(json,Json) ?? throw new InvalidDataException("Missing character.");
        Check(data,exclude);
        return data;
    }

    internal static string Capture(MainCharacter body, Func<uint,bool>? exclude = null) =>
        Encode(Read(body,exclude),exclude);

    // Vitals and quest projections continue to advance between server ticks. Check
    // persistent identity and all inventory instance details independent of list order.
    private static IEnumerable<Stack> Sorted(Stack[] entries) => entries.OrderBy(e=>e.Form).ThenBy(e=>e.Worn)
        .ThenBy(e=>e.Poison).ThenBy(e=>e.Charge).ThenBy(e=>e.Health).ThenBy(e=>e.Count);
    internal static bool Same(Image a,Image b) =>
        a.Identity == b.Identity && a.Stats.Level == b.Stats.Level &&
        a.HasQuiver == b.HasQuiver && a.Arrows == b.Arrows &&
        Sorted(a.Items).SequenceEqual(Sorted(b.Items)) &&
        JsonSerializer.Serialize(a.Appearance,Json) == JsonSerializer.Serialize(b.Appearance,Json);

    // During this synchronous write, even the mutable values should read back.
    // Later frames use Same, since the game can already have advanced them.
    internal static bool Applied(Image actual,Image expected) =>
        Same(actual,expected) && actual.ServerSeeded == expected.ServerSeeded &&
        JsonSerializer.Serialize(actual.Stats,Json) == JsonSerializer.Serialize(expected.Stats,Json) &&
        JsonSerializer.Serialize(actual.Prices,Json) == JsonSerializer.Serialize(expected.Prices,Json) &&
        JsonSerializer.Serialize(actual.Journal,Json) == JsonSerializer.Serialize(expected.Journal,Json);

    internal static bool Matches(MainCharacter body,string json,Func<uint,bool>? exclude = null) =>
        body.IsValid && Same(Read(body,exclude),Decode(json,exclude));

    private static NetworkFormId Form(uint id) => new() { FormId = new FormId(id) };

    private static void Apply(MainCharacter body,Image data,Func<uint,bool>? exclude)
    {
        var handle = EntityHandle.Of(in body);
        bool journal = body.TryAs<Journal>(out var log);
        bool priced = body.TryAs<ItemValuesMixin>(out var prices);
        if (journal != (data.Journal != null) || priced != (data.Prices != null))
            throw new InvalidDataException("Different character components in this client.");
        var identity = data.Identity;
        body.BaseId = Form(identity.Base);
        body.Name = identity.Name.Long();
        body.Race = new FormId(identity.Race);
        body.IsFemale = identity.Female;
        body.Class = new FormId(identity.Class);
        body.Birthsign = new FormId(identity.Birthsign);
        var a = data.Appearance;
        body.Sex = a.Sex;
        body.RacePath = a.RacePath.Long();
        body.EyeMaterialPath = a.Eye.Long();
        body.FaceMorphsSourcePath = a.MorphSource.Long();
        body.FaceBaseMeshPath = a.FaceMesh.Long();
        body.SkinParameterDefinitionsPath = a.SkinDefinitions.Long();
        body.HairPath = a.Hair.Long();
        body.EyebrowsPath = a.Brows.Long();
        body.MustachePath = a.Mustache.Long();
        body.BeardPath = a.Beard.Long();
        body.SenescenceLevel = a.Age;
        body.CustomisationEyeMaterialIndex = a.EyeIndex;
        body.CustomisationHairIndex = a.HairIndex;
        body.CustomisationEyebrowsIndex = a.BrowsIndex;
        body.CustomisationMustacheIndex = a.MustacheIndex;
        body.CustomisationBeardIndex = a.BeardIndex;
        body.ClearFaceMorph();
        foreach (var p in a.Morphs) body.AddFaceMorph(p.Key.Long(),p.Value);
        body.ClearSkinParam();
        foreach (var p in a.Skin) body.AddSkinParam(p.Key.Long(),p.Value);
        body.ClearSkinColor();
        foreach (var p in a.Colors) body.AddSkinColor(p.Key.Long(),p.Value.Value());
        body.ClearBoneScaling();
        foreach (var p in a.Bones) body.AddBoneScaling(p.Key.Long(),p.Value);
        body.ClearFaceMatOverride();
        foreach (var p in a.Materials) body.AddFaceMatOverride(p.Key.Long(),p.Value.Long());
        // Hair tint is available only on the mapped component in SDK 1.3.
        ref var raw = ref handle.GetComponent<AppearanceComponent>();
        raw.ClearHairColor();
        foreach (var p in a.HairColors) raw.AddHairColor(p.Key,p.Value.Value());
        raw.MarkChangedFromApi();

        var s = data.Stats;
        body.Level = s.Level;
        body.LevelExperience = s.Experience;
        body.ClearBaseSkillAttribute();
        foreach (var p in s.Skills) body.AddBaseSkillAttribute(p.Key,p.Value);
        body.ClearEffectAttribute();
        foreach (var p in s.Effects) body.AddEffectAttribute(p.Key,p.Value);
        body.ClearSocialAttribute();
        foreach (var p in s.Social) body.AddSocialAttribute(p.Key,p.Value);
        body.HpBase = s.MaxHp;
        body.MagickaBase = s.MaxMagicka;
        body.FatigueBase = s.MaxFatigue;
        body.Hp = s.Hp;
        body.Magicka = s.Magicka;
        body.Fatigue = s.Fatigue;

        // Leave live quest control tokens alone, including their original counts.
        for (int i=body.ItemsCount-1; i>=0; i--)
            if (exclude?.Invoke(body.GetItems(i).FormId.FormId.Value) != true) body.RemoveAtItems(i);
        foreach (var e in data.Items)
        {
            var entry = new InventoryEntry(Form(e.Form),e.Count,e.Worn)
            {
                Poison = Form(e.Poison), Health = e.Health, Charge = e.Charge
            };
            body.AddItems(in entry);
        }
        body.IsServerSeeded = data.ServerSeeded;
        body.HasQuiver = data.HasQuiver;
        body.ArrowCount = data.Arrows;
        if (data.Prices is { } saved)
        {
            var remove = new List<uint>();
            foreach (var p in prices.GetValues())
                if (exclude?.Invoke(p.Key) != true) remove.Add(p.Key);
            foreach (var key in remove) prices.RemoveValues(key);
            foreach (var p in saved)
                prices.AddValues(p.Key, new ItemValue { Value=p.Value.Value, HasComputedValue=p.Value.Computed });
        }
        if (data.Journal is { } entries)
        {
            log.ClearCompassTargets();
            log.ClearQuests();
            foreach (var q in entries)
                log.AddQuests(new QuestEntry { QuestId=q.Id, Name=q.Name.Short(), StageText=q.StageText.Long(),
                    CurrentStage=q.Stage, Phase=q.Phase, Audience=q.Audience });
        }
    }

    internal static void Restore(MainCharacter body,string json,Func<uint,bool>? exclude = null)
    {
        var next = Decode(json,exclude);
        var before = Read(body,exclude);
        Check(before,exclude);
        try
        {
            Apply(body,next,exclude);
            if (!Applied(Read(body,exclude),next))
                throw new InvalidOperationException("ReadyM did not apply the character.");
        }
        catch
        {
            Apply(body,before,exclude);
            throw;
        }
    }
}
