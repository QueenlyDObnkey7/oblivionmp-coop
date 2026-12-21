using CoopQuestSync.Client;
using Microsoft.Extensions.Logging;
using OblivionMP.SDK;
using OblivionMP.SDK.Common.Archetypes;
using ReadyM.Api.Idents;
using RedDiamond.Coop.Client;

internal static class RoomIntroTests
{
    internal static void Run(Action<bool, string> check)
    {
        var lobby = new Lobby();
        var cef = new ReadyM.Cef.CefHost();
        var client = new RoomIntroRpc();
        var server = new RedDiamond.Coop.Server.RoomIntroRpc();
        var player = new PlayerId(9);
        var me = new MainCharacter();
        var players = new IPlayers { LocalMainCharacter = me };
        var ui = new IUserInterface();
        var input = new IInput { Ready = true };
        var menus = new CharacterMenus(players, input, ui, new ILogger());
        var flow = new RoomIntro(client, lobby, cef, players, input, ui, menus);
        void Frames(int count = 10) { for (int i = 0; i < count; i++) flow.Tick(); }
        void Choose() { ui.Open = true; Frames(3); ui.Open = false; Frames(4); }
        string first = Guid.NewGuid().ToString("N"), second = Guid.NewGuid().ToString("N");
        var finished = new List<(PlayerId, string)>();
        server.Finished += (sender, nonce) => finished.Add((sender, nonce));
        server.Begin(player, first, true);
        check(server.Requests.Single() == (player, first, true), "server targets one player");
        server.Receive(player, "invalid");
        server.Receive(player, Guid.Empty.ToString("N"));
        check(finished.Count == 0, "reject malformed or empty closure ticket");

        flow.Connect();
        OpeningFilm.Available = true;
        OpeningFilm.Playing = true;
        OpeningFilm.Finished = false;
        int before = OpeningFilm.Begins;
        client.Receive(first, true);
        client.Receive(first, true);
        Frames();
        check(OpeningFilm.Begins == before, "lobby prevents playback");
        cef.Visible = false;
        Frames();
        check(OpeningFilm.Begins == before, "cursor ownership prevents playback");
        lobby.cursor.Held = false;
        input.Ready = false;
        Frames();
        check(OpeningFilm.Begins == before, "wait for restored input");
        input.Ready = true;
        me.IsDead = true;
        Frames();
        check(OpeningFilm.Begins == before, "wait for live body");
        me.IsDead = false;
        Frames();
        client.Receive(first, true);
        Frames();
        check(OpeningFilm.Begins == before + 1 && me.Sequence == "", "exactly one movie in prison");
        OpeningFilm.Finished = true;
        Frames();
        check(me.Sequence == "R" && client.Results.Count == 0, "no ack until native creator closes");
        Choose();
        check(client.Results.Single() == first, "prison closes after race");
        server.Receive(player, first);
        check(finished.Single() == (player, first), "closure forwards the authenticated sender");

        client.Receive(second, false);
        client.Receive(first, true); // obsolete resend must not replace the pending sewer menus
        for (int i = 0; i < 3; i++)
        {
            Frames();
            check(!client.Results.Contains(second), "full sewer creator pending");
            Choose();
        }
        check(client.Results.Last() == second && me.Sequence == "RRCB", "next room receives full creator");
        client.Receive(first, true);
        Frames();
        check(client.Results.Last() == first && OpeningFilm.Begins == before + 1 && me.Sequence == "RRCB",
            "old completion can be re-acknowledged without replaying it");

        string cancelled = Guid.NewGuid().ToString("N");
        server.Cancel(player, cancelled);
        check(server.Cancellations.Single() == (player, cancelled), "cancel targeted");
        client.ReceiveCancel(cancelled);
        client.Receive(cancelled, true);
        Frames();
        check(OpeningFilm.Begins == before + 1, "late start after cancellation ignored");
        string third = Guid.NewGuid().ToString("N");
        OpeningFilm.Finished = false;
        client.Receive(third, true);
        Frames();
        check(input.Enter != null, "next world playback owns skip key");
        client.ReceiveCancel(third);
        check(input.Enter == null && !client.Results.Contains(third), "leave cancels playback without completing creation");
        client.Receive(third, true);
        Frames();
        check(OpeningFilm.Begins == before + 2 && me.Sequence == "RRCB", "duplicate after leave ignored");
        flow.Disconnect();
        client.Receive(Guid.NewGuid().ToString("N"), true);
        Frames();
        check(OpeningFilm.Begins == before + 2, "stopped service unsubscribed");
    }
}
