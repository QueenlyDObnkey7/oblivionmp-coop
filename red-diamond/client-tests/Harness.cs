// Run with dotnet run --project client-tests from red-diamond.
// Exercise the real client logic without a game session or a live relay.
using ReadyM.Cef;
using OblivionMP.SDK;
using Microsoft.Extensions.Logging;

namespace RedDiamond.Coop.Client;

public partial class Lobby
{
    public partial void SendCampaignFocus(BrowserHandle browser, bool mouse) { }
    public partial void SendCampaignReply(BrowserHandle browser, int requestId, bool ok, string payload) { }
    private static int count;
    private static void Check(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(scenario);
        count++;
    }

    public static void Main()
    {
        var players = new IPlayers();
        var cef = new CefHost();
        var keys = new IInput();
        var ui = new IUserInterface();
        var rpc = new LobbyRpc();
        var log = new ILogger();
        var lobby = new Lobby(cef, players, keys, rpc, log, ui);
        BrowserHandle browser = new(1);

        void Tick(int elapsed = 1)
        {
            Environment.TickCount64 += elapsed;
            lobby.Update();
        }
        void Toggle()
        {
            keys.key!();
            Tick();
        }

        lobby.Start();
        Tick();
        Check(cef.released, "No character yet");
        players.LocalMainCharacter = new();
        ui.Creating = true;
        Tick();
        Check(cef.released, "Creator blocks launch");
        ui.Creating = false;
        Tick();
        Tick(349);
        Check(cef.released, "Debouncing game input");
        Tick();
        Check(cef.visible && !cef.ui, "Wait for web page before capturing input");
        lobby.OnCampaignPageReady(new(2));
        Tick();
        Check(!cef.ui, "Ignore foreign page");
        lobby.OnCampaignPageReady(browser);
        Tick();
        Check(cef.focused, "Cursor and keyboard acquired");
        keys.game = false;
        Toggle();
        Check(cef.released, "Alt+L still closes when the lobby owns input");
        Toggle();
        Check(cef.released, "Do not open when another game UI owns input");
        keys.game = true;
        Toggle();
        Check(cef.focused, "Reopen via key");
        lobby.OnCampaignDismiss(browser);
        Tick();
        Check(cef.released, "Escape");
        lobby.OnCampaignRequest(browser, 1, "rooms", "{}");
        Check(rpc.sent == 0, "No requests while hidden");

        Toggle();
        int id = 1;
        foreach (string action in new[] { "resume", "create", "invite", "leave", "return" })
        {
            int calls = cef.calls;
            lobby.OnCampaignRequest(browser, ++id, action, "{}");
            Tick(300);
            Check(cef.calls == calls, action + " pauses cursor refresh on request");
            rpc.Respond(id, false);
            Tick();
            Check(cef.calls == calls + 1, action + " resumes cursor refresh on rejection");
            lobby.OnCampaignRequest(browser, ++id, action, "{}");
            rpc.Respond(id, true);
            lobby.OnCampaignRequest(browser, ++id, "arrival", "{}");
            rpc.Respond(id, true);
            Tick(10000);
            Check(cef.calls == calls + 1, action + " preserves travel guard while polling");
            Tick(25000);
            Check(cef.calls == calls + 2, action + " travel guard expires");
            lobby.OnCampaignEntered(browser);
            Tick();
            Check(cef.released, action + " relinquishes input on arrival or dismissal");
            Toggle();
            Check(cef.focused, action + " reopens via Alt+L");
        }

        ui.Creating = true;
        Tick();
        Check(cef.released, "Yield to creator");
        ui.Creating = false;
        Toggle();
        players.LocalMainCharacter = null;
        Tick();
        Check(cef.released, "Player unloaded");
        players.LocalMainCharacter = new();
        cef.failFocus = true;
        Toggle();
        Check(cef.released && log.Errors == 1, "Partial focus failure");
        cef.failFocus = false;
        Toggle();
        cef.failHide = true;
        Toggle();
        Check(cef.released && log.Errors == 2, "Partial cleanup failure");
        cef.failHide = false;
        Toggle();
        lobby.Stop();
        Check(cef.released && keys.key == null, "Shutdown and unbind");
        CheckCursorRecovery();
        Console.WriteLine(count + " lobby checks passed.");
    }

    private static void CheckCursorRecovery()
    {
        bool mouse = false, ui = false, fail = true;
        int errors = 0;
        var cursor = new LobbyCursor(b => ui = b, b =>
        {
            mouse = b;
            if (fail) throw new Exception();
        }, _ => errors++);
        Check(!cursor.TryAcquire(false) && !ui && !mouse, "No game input");
        Check(!cursor.TryAcquire(true) && !ui && !mouse && errors == 2 && !cursor.Held,
              "Mouse acquisition and rollback failure");
        fail = false;
        Check(cursor.TryAcquire(true) && ui && mouse && cursor.Held, "Acquire after failure");
        fail = true;
        Check(!cursor.Maintain() && !ui && !mouse && !cursor.Held, "Refresh failure cleanup");
        cursor.Release();
        Check(errors == 4, "Idempotent release");
    }
}
