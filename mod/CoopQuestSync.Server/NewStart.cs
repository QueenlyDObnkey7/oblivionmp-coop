using System.Globalization;
using Microsoft.Extensions.Logging;
using OblivionMp.ChatMod.Common;
using OblivionMp.ChatMod.Serverside;
using OblivionMP.SDK.Common.Archetypes;
using OblivionMP.SDK.Common.Archetypes.Mixins;
using OblivionMP.SDK.Serverside.Items;
using ReadyM.Api.Idents;
using ReadyM.Relay.Common.Oblivion;
using ReadyM.Relay.Common.Oblivion.ECS.Values;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Server.Entities;

namespace CoopQuestSync.Server;

/// <summary>
/// Where a new player starts: in the prison with the game's own intro, or at the sewer exit with the intro skipped.
///
/// The plugin's CQSNewStart quest holds CQSIntro while the player hasn't left the sewers (1 in the prison intro, 2 when no
/// intro runs). For such a player, this service gives CQSStartOffer: count 1 opens a window with both starts, count 2 a
/// note that they start at the sewer exit. The prison is only offered until someone has left the sewers on this server
/// (setting PrisonStart): the Emperor and the Blades are shared NPCs, so once the intro has played, the Emperor stays
/// dead and the doors stay open for everyone.
///
/// The skip happens in the player's own game (the plugin: MQ02 10 and 20, the intro's topics, stop the intro, move to
/// just inside the sewer gate), then the plugin gives back CQSStartDone. This service then hands out the Amulet of Kings
/// and the starter kit (marked with CQSStartKit so it happens once), and asks the player's game to open the race, class
/// and birthsign menus. The sewer gate's own script offers to change them again before going out, which sets MQ01 88 and
/// ends the intro. <see cref="QuestTokenSync"/> holds the party's quest progress until then.
///
/// If OblivionMP ever stops starting new characters in the prison (CQSIntro 2: never left the sewers, no intro running),
/// the sewer exit start still works, and the log says the game's start has changed.
/// </summary>
[Service]
public sealed partial class NewStart(IEntities entities, QuestTokenSync sync, Inventories inventories, CoopRpc rpc,
    QuestSyncConfig config, IChat chat, ILogger logger)
{
    /// <summary>The Amulet of Kings, in Oblivion.esm (the first plugin of every load order).</summary>
    public const uint AmuletOfKings = 0x000250A0;

    private static readonly QuestStage AmuletDelivered = new("MQ02", 50);

    private readonly Dictionary<PlayerId, string> _told = new();
    /// <summary>Players seen in the sewers (or the prison) on this server, and whether they took the intro skip.</summary>
    private readonly Dictionary<PlayerId, bool> _inSewers = new();
    /// <summary>The server had no saved world when the mod started: nobody has played the intro in this one.</summary>
    private bool _newWorld;
    private List<(uint FormId, int Count)>? _kit;
    /// <summary>
    /// Players whose character menus wait for them to stand at the sewer exit: since when, and since when they are there.
    /// The plugin gives CQSStartDone just before it moves the player, so the menus asked for at once opened during
    /// that load: the race menu's camera came up without its screen (2026-11-14).
    /// </summary>
    private readonly Dictionary<PlayerId, (DateTime Asked, DateTime? There)> _menusDue = new();

    private TokenMap Map => sync.Map;

    // A pass can see the same transient PlayerId reused after a disconnect.
    // Bind the request to the exact connected view and discard stale acknowledgements.
    private sealed class CampaignAttempt(QuestTokenSync.PlayerView view)
    {
        internal readonly QuestTokenSync.PlayerView View = view;
        internal readonly string Ticket = Guid.NewGuid().ToString("N");
        internal bool Closed;
    }
    private readonly Dictionary<PlayerId, CampaignAttempt> _creation = new();
    private readonly Dictionary<PlayerId, QuestTokenSync.PlayerView> _visits = new();

    private void CreationClosed(PlayerId id, string ticket)
    {
        if (_creation.TryGetValue(id, out var request) && request.Ticket == ticket &&
            sync.Players.TryGetValue(id, out var view) && ReferenceEquals(view, request.View))
            request.Closed = true;
    }

    private void AskCreator(PlayerId id, QuestTokenSync.PlayerView view, bool prison)
    {
        var request = _creation[id] = new(view);
        rpc.SendCampaignCreation(id, request.Ticket, prison);
        logger.LogInformation("[QuestSync] Requested campaign creation at {Place}.", prison ? "Imperial Prison" : "sewer exit");
    }

    private bool CampaignStart(MainCharacter main, QuestTokenSync.PlayerView view, uint slot, int offer, int prison, int done, int kit)
    {
        var id = main.PlayerId;
        if (!_visits.TryGetValue(id, out var previous) || !ReferenceEquals(previous, view))
        {
            _visits[id] = view;
            _creation.Remove(id);
            _told.Remove(id);
            _inSewers.Remove(id);
        }
        if (_creation.TryGetValue(id, out var request))
        {
            if (request.Closed && view.Area != null && !main.IsDead)
            {
                _creation.Remove(id);
                sync.CharacterSetUp(id, done: true);
                logger.LogInformation("[QuestSync] Character menus closed. Tutorial progress remains in the game.");
            }
            return true;
        }

        // On a world load the intro count can briefly lag the durable sewer-exit
        // token. A completed character never needs a start offer or a skip token.
        if (view.Intro != 0 && view.Stages.Contains(new QuestStage("MQ01", 88)))
        {
            if (view.Fresh) sync.CharacterSetUp(id, done: false);
            return true;
        }
        // The ESP starts the intro again on a partial rejoin, but its shared NPCs
        // cannot perform twice. Let its existing rejoin logic finish the transition.
        // Do NOT add CQSStartPrison on a fresh visit. The ESP interprets that as
        // "returned to the prison", skipping directly to the sewer gate.
        if (!view.Fresh && view.Intro == 1 && prison == 0 && done == 0)
        {
            if (!view.StartedFresh && view.Area != null && _told.GetValueOrDefault(id) != "resuming")
            {
                inventories.Add(main.As<Equipment>(), new InventoryEntry(new FormId(slot << 24 | Map.StartPrisonLocalId), 1, 0));
                Tell(id, "resuming", "{Player} returned during the intro. Continuing at the shared sewer checkpoint.");
            }
            _inSewers[id] = false;
            return true;
        }
        if (!view.Fresh) return false;
        if (main.Level > 1 || view.Stages.Contains(new QuestStage("MQ01", 88)))
        {
            // Never reopen creation over a played character.
            sync.CharacterSetUp(id, done: false);
            return true;
        }
        if (view.Area is not { } area || view.InDialogue || main.IsDead || view.Intro == 0)
            return true;
        if (done > 0)
        {
            if (GameData.AreaKey(area) != FreshCharacter.SewerExit.Area) return true;
            _inSewers[id] = prison == 0;
            if (kit == 0) GiveStart(main, view, slot, rejoined: prison > 0);
            if (prison == 0) AskCreator(id, view, prison: false);
            else sync.CharacterSetUp(id, done: false);
            return true;
        }
        if (prison > 0) return true; // ESP is already taking this character to the exit.
        if (Wanted(view) != 1) return false; // Late joiner. The ESP advances MQ01 and moves to the gate.
        if (offer > 0) sync.Take(main, slot << 24 | Map.StartOfferLocalId, offer);
        _inSewers[id] = false;
        AskCreator(id, view, prison: true);
        return true;
    }

    private void Start()
    {
        if (Map.IntroLocalId == 0)
        {
            logger.LogWarning("[QuestSync] The plugin's tables have no new-player start: new players get the game's own start.");
            return;
        }
        _kit = ParseKit(config.StarterKitItems, logger);
        _newWorld = PlayerSaves.WorldIsNew() == true;
        sync.Passed += OnPassed;
        if (config.NativeCampaign) rpc.CreationFinished += CreationClosed;
    }

    private void Stop()
    {
        sync.Passed -= OnPassed;
        rpc.CreationFinished -= CreationClosed;
    }

    /// <summary>After every pass over the inventories, on the game loop.</summary>
    private void OnPassed()
    {
        if (_newWorld)
        {
            _newWorld = false;
            if (sync.SewersLeft)
            {
                sync.SewersLeft = false;
                sync.MarkDirty();
                logger.LogInformation("[QuestSync] The server made a new world: the prison intro can be played again.");
            }
        }
        var now = DateTime.UtcNow;
        foreach (var main in entities.Query<MainCharacter>())
        {
            var id = main.PlayerId;
            if (!sync.Players.TryGetValue(id, out var view) || view.ModIndex is not { } slot || view.Phase != QuestTokenSync.Phase.Ready)
                continue;
            if (_menusDue.ContainsKey(id))
                MenusWhenThere(id, view, now);
            var offer = Count(view, Map.StartOfferLocalId);
            var prison = Count(view, Map.StartPrisonLocalId);
            var done = Count(view, Map.StartDoneLocalId);
            var kit = Count(view, Map.StartKitLocalId);
            if (config.NativeCampaign && CampaignStart(main, view, slot, offer, prison, done, kit))
                continue;

            // A player who chose the prison and rejoined during the intro also has CQSStartDone (the plugin took the
            // skip for them): they played the intro.
            if (view.Intro > 0)
                _inSewers[id] = done > 0 && prison == 0;
            if (view.Intro == 0)
            {
                // Out of the sewers after playing the intro here: the shared Emperor and Blades have played their part.
                // Not for a character that was already out when it joined (OblivionMP's preset start), nor for one
                // who took the skip (the prison was never played).
                if (_inSewers.Remove(id, out var skipped) && !skipped && !sync.SewersLeft)
                {
                    sync.SewersLeft = true;
                    sync.MarkDirty();
                    logger.LogInformation("[QuestSync] {Player} played the intro and left the sewers: from now on, new players start at the sewer exit.", sync.Nickname(id));
                }
                if (offer > 0)
                    sync.Take(main, slot << 24 | Map.StartOfferLocalId, offer);
                Tell(id, "out", null);
                TakeSpareAmulet(main, view);
                continue;
            }

            if (prison > 0 || done > 0)
            {
                // Just chose the prison (the window was up in this session): name, race and face now, as the intro's
                // first menu would have (the start save is past it). Not again on a rejoin while still in the intro.
                if (prison > 0 && _told.GetValueOrDefault(id) == "ask")
                {
                    rpc.SendChooseRace(id);
                    logger.LogInformation("[QuestSync] {Player} chose the prison intro: opening the race menu.", sync.Nickname(id));
                }
                if (offer > 0)
                    sync.Take(main, slot << 24 | Map.StartOfferLocalId, offer);
                if (done > 0 && kit == 0)
                    GiveStart(main, view, slot, rejoined: prison > 0);
                Tell(id, done > 0 && prison > 0 ? "rejoined" : prison > 0 ? "prison" : "skipped",
                    done > 0 && prison > 0
                        ? "{Player} came back during the prison intro, which can't be played again: they're at the sewer exit now. The party's progress waits until they go through the gate."
                    : prison > 0
                        ? "{Player} chose the prison intro. The party's progress waits until they leave the sewers."
                        : "{Player} is at the sewer exit. The party's progress waits until they go through the gate.");
                continue;
            }

            var want = Wanted(view);
            if (offer < want)
                inventories.Add(main.As<Equipment>(), new InventoryEntry(new FormId(slot << 24 | Map.StartOfferLocalId), want - offer, 0));
            else if (offer > want)
                sync.Take(main, slot << 24 | Map.StartOfferLocalId, offer - want);
            if (want == 0)
                Tell(id, "game", "{Player} hasn't left the sewers yet; the mod leaves the start to the game (setting New players: off).");
            else if (view.Intro == 2)
                Tell(id, "changed", "{Player} never left the sewers, but the game's intro isn't running: OblivionMP's new-player start has changed. Offering the sewer exit start.", warn: true);
            else
                Tell(id, want == 1 ? "ask" : "sewers", want == 1
                    ? "{Player} is new: asking where they want to start (prison or sewer exit)."
                    : "{Player} is new: they start at the sewer exit" + (sync.Settings.NewStart == "sewers" ? "." : " (someone already left the sewers on this server)."));
        }
        foreach (var id in _visits.Keys.Where(id => !sync.Players.ContainsKey(id)).ToList())
        {
            _creation.Remove(id);
            _visits.Remove(id);
        }
        foreach (var id in _told.Keys.Where(id => !sync.Players.ContainsKey(id)).ToList())
            _told.Remove(id);
        foreach (var id in _inSewers.Keys.Where(id => !sync.Players.ContainsKey(id)).ToList())
            _inSewers.Remove(id);
        foreach (var id in _menusDue.Keys.Where(id => !sync.Players.ContainsKey(id)).ToList())
            _menusDue.Remove(id);
    }

    /// <summary>CQSStartOffer's count: 0 no window, 1 the prison or the sewer exit, 2 the sewer exit only.</summary>
    private int Wanted(QuestTokenSync.PlayerView view)
    {
        var settings = sync.Settings;
        if (settings.NewStart == "off")
            return 0;
        var prison = view.Intro == 1 && settings.NewStart == "ask"
                     && (settings.PrisonStart == "always" || settings.PrisonStart == "fresh" && !sync.SewersLeft);
        return prison ? 1 : 2;
    }

    /// <summary>The player stands at the sewer exit: the amulet, the kit, and the character menus.</summary>
    /// <param name="rejoined">Chose the prison and came back during the intro: the character is made already.</param>
    private void GiveStart(MainCharacter main, QuestTokenSync.PlayerView view, uint slot, bool rejoined = false)
    {
        var name = sync.Nickname(main.PlayerId);
        var equipment = main.As<Equipment>();
        var delivered = sync.Shared.TryGetValue(AmuletDelivered.Quest, out var mq02) && mq02.Contains(AmuletDelivered.Stage);
        var amulet = !delivered && view.Previous.GetValueOrDefault(AmuletOfKings) == 0;
        if (amulet)
            inventories.Add(equipment, new InventoryEntry(new FormId(AmuletOfKings), 1, 0));
        var kit = sync.Settings.StarterKit && !(rejoined && config.NativeCampaign) ? _kit ?? [] : [];
        foreach (var (formId, count) in kit)
            inventories.Add(equipment, new InventoryEntry(new FormId(formId), count, 0));
        inventories.Add(equipment, new InventoryEntry(new FormId(slot << 24 | Map.StartKitLocalId), 1, 0));
        // These are the server's gifts, not something the player picked up: don't share the amulet as a quest item.
        view.SkipItemDiff = true;
        logger.LogInformation("[QuestSync] {Player}: start at the sewer exit: {Amulet}, {Kit} starter item(s).", name,
            amulet ? "gave the Amulet of Kings" : delivered ? "no amulet (Jauffre already has it)" : "already has the amulet", kit.Count);

        if (rejoined)
        {
            chat.SendTo(main.PlayerId, "You left during the prison intro, and the prison can't be played twice: you're at the sewer exit now"
                + (delivered ? ". Your party has already brought the Amulet of Kings to Jauffre." : ", with the Amulet of Kings.")
                + " Go through the gate to join your party.", ChatLineKind.System);
            return;
        }
        if (config.NativeCampaign) return;
        _menusDue[main.PlayerId] = (DateTime.UtcNow, null);
        chat.SendTo(main.PlayerId, delivered
            ? "You start at the sewer exit. Make your character, then go through the gate. Your party has already brought the Amulet of Kings to Jauffre."
            : "You start at the sewer exit with the Amulet of Kings. Make your character, then go through the gate.", ChatLineKind.System);
    }

    /// <summary>
    /// Opens the character menus once the player has stood at the sewer exit for a few seconds (the move's load is over),
    /// or after a minute anyway.
    /// </summary>
    private void MenusWhenThere(PlayerId id, QuestTokenSync.PlayerView view, DateTime now)
    {
        var (asked, there) = _menusDue[id];
        var here = view.Area is { } a && GameData.AreaKey(a) == FreshCharacter.SewerExit.Area;
        there = here ? there ?? now : null;
        _menusDue[id] = (asked, there);
        var settled = there is { } since && now - since >= FreshCharacter.ArriveSettle;
        var late = now - asked > FreshCharacter.TravelTimeout;
        if (!settled && !late)
            return;
        _menusDue.Remove(id);
        if (settled)
            logger.LogInformation("[QuestSync] {Player} is at the sewer exit: opening the character menus.", sync.Nickname(id));
        else
            logger.LogWarning("[QuestSync] {Player} isn't at the sewer exit a minute after the skip: opening the character menus where they are.", sync.Nickname(id));
        rpc.SendMakeCharacter(id);
    }

    /// <summary>Jauffre has the amulet: the copies the other players were given at the start go away.</summary>
    private void TakeSpareAmulet(MainCharacter main, QuestTokenSync.PlayerView view)
    {
        if (!sync.Settings.TakeSpareAmulets || view.CatchingUp || !view.Stages.Contains(AmuletDelivered))
            return;
        if (!sync.Shared.TryGetValue(AmuletDelivered.Quest, out var mq02) || !mq02.Contains(AmuletDelivered.Stage))
            return;
        var have = view.Previous.GetValueOrDefault(AmuletOfKings);
        if (have <= 0)
            return;
        sync.Take(main, AmuletOfKings, have);
        view.Previous[AmuletOfKings] = 0;
        view.SkipItemDiff = true;
        logger.LogInformation("[QuestSync] {Player}: took {Count} spare Amulet of Kings (Jauffre has it).", sync.Nickname(main.PlayerId), have);
        chat.SendTo(main.PlayerId, "Jauffre has the Amulet of Kings now, so your copy is gone.", ChatLineKind.System);
    }

    /// <summary>
    /// Admin: offers the start again to a player who hasn't left the sewers (takes their answer, so the window comes back).
    /// Returns what happened, for the reply.
    /// </summary>
    public string OfferAgain(PlayerId id)
    {
        if (!sync.Players.TryGetValue(id, out var view) || view.ModIndex is not { } slot)
            return "That player's plugin hasn't been found yet.";
        if (view.Intro == 0)
            return $"{sync.Nickname(id)} has already left the sewers.";
        foreach (var main in entities.Query<MainCharacter>())
        {
            if (main.PlayerId != id)
                continue;
            foreach (var local in new[] { Map.StartPrisonLocalId, Map.StartDoneLocalId, Map.StartKitLocalId })
                if (Count(view, local) is var n and > 0)
                    sync.Take(main, slot << 24 | local, n);
            _told.Remove(id);
            return $"{sync.Nickname(id)} gets the start window again.";
        }
        return "That player isn't in the game.";
    }

    /// <summary>Admin: the world was reset, nobody has played the intro here: the prison can be offered again.</summary>
    public void MarkPrisonFresh()
    {
        sync.SewersLeft = false;
        sync.MarkDirty();
        logger.LogInformation("[QuestSync] The prison intro is marked as not played: new players may start there again (until someone leaves the sewers).");
    }

    public string Describe()
    {
        var s = sync.Settings;
        var prison = s.NewStart != "ask" || s.PrisonStart == "never" ? "never offered"
            : s.PrisonStart == "always" ? "always offered"
            : sync.SewersLeft ? "not offered (someone has left the sewers on this server)" : "offered (nobody has left the sewers yet)";
        var players = string.Join(", ", sync.Players
            .Where(p => p.Value.ModIndex is not null)
            .Select(p => $"{sync.Nickname(p.Key)}: {StateOf(p.Value)}"));
        return $"New players: {s.NewStart}. Prison intro: {prison}. Starter kit: {(s.StarterKit ? "on" : "off")}." + (players.Length > 0 ? " " + players : "");
    }

    private string StateOf(QuestTokenSync.PlayerView view) =>
        view.Intro == 0 ? "out of the sewers"
        : Count(view, Map.StartDoneLocalId) > 0 ? "at the sewer exit"
        : Count(view, Map.StartPrisonLocalId) > 0 ? "in the prison intro"
        : Count(view, Map.StartOfferLocalId) > 0 ? "choosing a start"
        : view.Intro == 1 ? "in the prison intro" : "hasn't left the sewers";

    private static int Count(QuestTokenSync.PlayerView view, uint local) => local == 0 ? 0 : view.Own.GetValueOrDefault(local);

    /// <summary>Logs a player's start once per change of state.</summary>
    private void Tell(PlayerId id, string state, string? message, bool warn = false)
    {
        if (_told.TryGetValue(id, out var last) && last == state)
            return;
        _told[id] = state;
        if (message is null)
            return;
        if (warn)
            logger.LogWarning("[QuestSync] " + message, sync.Nickname(id));
        else
            logger.LogInformation("[QuestSync] " + message, sync.Nickname(id));
    }

    /// <summary>config.json StarterKitItems: "formid:count" pairs in hexadecimal, separated by commas.</summary>
    internal static List<(uint FormId, int Count)> ParseKit(string text, ILogger logger)
    {
        var kit = new List<(uint, int)>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split(':');
            if (bits.Length is 1 or 2 && uint.TryParse(bits[0].Trim().Replace("0x", "", StringComparison.OrdinalIgnoreCase),
                    NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var formId)
                && (bits.Length == 1 || int.TryParse(bits[1].Trim(), out _)))
                kit.Add((formId, bits.Length == 2 ? Math.Max(1, int.Parse(bits[1].Trim())) : 1));
            else
                logger.LogWarning("[QuestSync] StarterKitItems: can't read \"{Item}\" (form id in hexadecimal, a colon, a count).", part);
        }
        return kit;
    }
}
