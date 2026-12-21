using System.Text.Json;
using Microsoft.Extensions.Logging;
using OblivionMP.SDK;
using OblivionMpCSharpMod.Input;
using ReadyM.Cef;
using ReadyM.Cef.Rpc;
using ReadyM.SDK.Attributes;

namespace RedDiamond.Coop.Client;

[RpcHandlersFor(typeof(CampaignContracts))]
public sealed partial class LobbyRpc
{
    internal event Action<int, bool, string>? Reply;
    partial void OnLobbyReply(int requestId, bool ok, string payload) => Reply?.Invoke(requestId, ok, payload);
}

[Service]
public sealed partial class Lobby(CefHost cef, IPlayers players, IInput input, LobbyRpc rpc,
    ILogger logger, IUserInterface ui)
{
    private readonly LobbyCursor cursor = new(cef.SetUiInputMode, cef.SetCursorVisible,
        ex => logger.LogWarning(ex, "[Co-op] Lobby cursor handoff failed."));
    private IDisposable? toggleBinding;
    private ViewportHandle? viewport;
    private BrowserHandle? page;
    private bool seamless, launched, pageReady, pageNeedsFocus, closeRequested;
    private long firstInputReadyAt, nextCursorRefresh, ignoreCursorUntil;
    private int? travelRequest;

    private void Start()
    {
        cef.RegisterFolder("reddiamond-coop", Path.Combine(Path.GetDirectoryName(typeof(Lobby).Assembly.Location)!, "web"));
        rpc.Reply += Reply;
        toggleBinding = input.RegisterKeyBind(ModifierKeys.Alt, Key.L, Toggle);
    }

    private void Update()
    {
        if (viewport is { } view)
        {
            if (closeRequested || (cef.IsVisible(view) &&
                ((players.LocalMainCharacter is null && !(seamless && Environment.TickCount64 < ignoreCursorUntil)) || ui.IsCharacterCreatorOpen())))
            {
                Hide(view);
            }
            else if (pageNeedsFocus && cef.IsVisible(view) && (cursor.Held || input.CanApplyInput()))
            {
                Focus(view);
            }
            else if (cursor.Held)
            {
                if (!cef.IsVisible(view) || cef.InputModeOf(view) != CefInputMode.Exclusive)
                {
                    if (seamless && cef.IsVisible(view) && Environment.TickCount64 < ignoreCursorUntil)
                    {
                        pageNeedsFocus = true;
                        return;
                    }
                    Hide(view);
                    return;
                }
                // The game sometimes hides the cursor again. Never force it during travel.
                long now = Environment.TickCount64;
                if (now >= nextCursorRefresh && now >= ignoreCursorUntil)
                {
                    nextCursorRefresh = now + 250;
                    if (!cursor.Maintain() && page is { } browser)
                        SendCampaignFocus(browser, false);
                }
            }
        }

        if (launched) return;
        if (players.LocalMainCharacter is null || !input.CanApplyInput() || ui.IsCharacterCreatorOpen())
        {
            firstInputReadyAt = 0;
            return;
        }
        long tick = Environment.TickCount64;
        if (firstInputReadyAt == 0) firstInputReadyAt = tick;
        if (tick - firstInputReadyAt >= 350) Toggle();
    }

    private void Stop()
    {
        rpc.Reply -= Reply;
        if (viewport is { } view)
        {
            Hide(view);
            Unfocus(() => cef.DestroyViewport(view));
            viewport = null;
        }
        if (page is { } browser)
        {
            Unfocus(() => cef.DestroyBrowser(browser));
            page = null;
        }
        toggleBinding?.Dispose();
        toggleBinding = null;
        pageReady = launched = seamless = false;
        firstInputReadyAt = 0;
        cef.Unregister("reddiamond-coop");
    }

    private void Toggle()
    {
        // Closing must still work when the overlay owns input or the player unloads.
        if (viewport is { } current && cef.IsVisible(current))
        {
            Hide(current);
            return;
        }
        if (players.LocalMainCharacter is null || !input.CanApplyInput() || ui.IsCharacterCreatorOpen()) return;
        launched = true;
        if (viewport is not { } view)
        {
            view = cef.CreateViewport(zOrder: 120);
            viewport = view;
            var browser = cef.CreateBrowser();
            page = browser.Handle;
            cef.Assign(view, browser.Handle);
            browser.Navigate("readym://reddiamond-coop/");
        }
        cef.SetVisible(view, true);
        pageNeedsFocus = pageReady;
    }

    private void Focus(ViewportHandle view)
    {
        if (page is not { } browser) return;
        pageNeedsFocus = false;
        try
        {
            cef.SetInputMode(view, CefInputMode.Exclusive);
            bool mouse = cursor.TryAcquire(input.CanApplyInput());
            nextCursorRefresh = Environment.TickCount64 + 250;
            cef.SetFocusable(view, true);
            cef.SetFocused(view, true);
            cef.SetPageFocused(browser, true);
            SendCampaignFocus(browser, mouse);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[Co-op] Lobby input could not be focused.");
            Hide(view);
        }
    }

    private void Hide(ViewportHandle view)
    {
        closeRequested = pageNeedsFocus = false;
        travelRequest = null;
        ignoreCursorUntil = 0;
        try
        {
            if (page is { } browser) Unfocus(() => cef.SetPageFocused(browser, false));
            Unfocus(() => cef.SetFocused(view, false));
            Unfocus(() => cef.SetFocusable(view, false));
            Unfocus(() => cef.SetInputMode(view, CefInputMode.DisplayOnly));
            Unfocus(() => cef.SetVisible(view, false));
        }
        finally
        {
            cursor.Release();
        }
    }

    private void Unfocus(Action step)
    {
        try { step(); }
        catch (Exception ex) { logger.LogWarning(ex, "[Co-op] Lobby focus cleanup failed."); }
    }

    [ReceiveFromCef]
    private void OnCampaignPageReady(BrowserHandle sender)
    {
        if (page != sender || viewport is not { } view) return;
        pageReady = true;
        if (cef.IsVisible(view)) pageNeedsFocus = true;
    }

    [SendToCef]
    public partial void SendCampaignFocus(BrowserHandle browser, bool mouse);

    [ReceiveFromCef]
    private void OnCampaignDismiss(BrowserHandle sender)
    {
        if (page == sender && viewport is not null) closeRequested = true;
    }

    [ReceiveFromCef]
    private void OnCampaignRequest(BrowserHandle sender, int requestId, string action, string payload)
    {
        if (page != sender || viewport is not { } view || !cef.IsVisible(view)) return;
        if (action is "create" or "resume" or "invite" or "leave" or "return")
        {
            travelRequest = requestId;
            ignoreCursorUntil = Environment.TickCount64 + 8000;
        }
        rpc.SendLobbyRequest(requestId, action, payload);
    }

    [ReceiveFromCef]
    private void OnCampaignEntered(BrowserHandle sender) => OnCampaignDismiss(sender);

    private void Reply(int requestId, bool ok, string payload)
    {
        if (ok && !seamless && payload.Contains("\"seamless\"", StringComparison.Ordinal))
        {
            try
            {
                using var result = JsonDocument.Parse(payload);
                seamless = result.RootElement.ValueKind == JsonValueKind.Object &&
                    result.RootElement.TryGetProperty("seamless", out var enabled) && enabled.ValueKind == JsonValueKind.True;
            }
            catch (JsonException) { }
        }
        if (travelRequest == requestId)
        {
            travelRequest = null;
            ignoreCursorUntil = ok ? Environment.TickCount64 + (seamless ? 90000 : 35000) : 0;
        }
        if (page is { } browser) SendCampaignReply(browser, requestId, ok, payload);
    }

    [SendToCef]
    public partial void SendCampaignReply(BrowserHandle browser, int requestId, bool ok, string payload);
}
