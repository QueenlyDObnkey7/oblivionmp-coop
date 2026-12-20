// Minimal substitutes for the SDK and its generated RPC methods. No game binaries needed.
using OblivionMpCSharpMod.Input;

namespace ReadyM.SDK.Attributes
{
    public class ServiceAttribute : Attribute { }
    public class RpcHandlersForAttribute : Attribute { public RpcHandlersForAttribute(Type t) { } }
}
namespace ReadyM.Cef.Rpc
{
    public class ReceiveFromCefAttribute : Attribute { }
    public class SendToCefAttribute : Attribute { }
}
namespace Microsoft.Extensions.Logging
{
    public class ILogger { public int Errors; public void LogWarning(Exception ex, string msg) { Errors++; } }
}
namespace OblivionMpCSharpMod.Input
{
    public enum ModifierKeys { Alt }
    public enum Key { L }
}
namespace OblivionMP.SDK
{
    public class IPlayers { public object? LocalMainCharacter; }
    public class IUserInterface { public bool Creating; public bool IsCharacterCreatorOpen() => Creating; }
    public class IInput : IDisposable
    {
        public Action? key; public bool game = true;
        public bool CanApplyInput() => game;
        public IDisposable RegisterKeyBind(ModifierKeys m, Key k, Action a) { key = a; return this; }
        public void Dispose() { key = null; }
    }
}
namespace ReadyM.Cef
{
    public record struct BrowserHandle(int Id);
    public record struct ViewportHandle(int Id);
    public class Browser { public BrowserHandle Handle => new(1); public void Navigate(string s) { } }
    public enum CefInputMode { DisplayOnly, Bubbling, Exclusive }
    public class CefHost
    {
        public bool ui, mouse, visible, focus, focusable, pageFocus, failFocus, failHide;
        public int calls;
        public CefInputMode mode;
        public void SetUiInputMode(bool state) => ui = state;
        public void SetCursorVisible(bool state) { mouse = state; calls++; }
        public void RegisterFolder(string s, string t) { }
        public void Unregister(string s) { }
        public bool IsVisible(ViewportHandle h) => visible;
        public void SetVisible(ViewportHandle h, bool b) => visible = b;
        public void SetFocusable(ViewportHandle h, bool b) => focusable = b;
        public void SetFocused(ViewportHandle h, bool b) { focus = b; if (b && failFocus) throw new Exception(); }
        public void SetPageFocused(BrowserHandle h, bool b) { pageFocus = b; if (!b && failHide) throw new Exception(); }
        public void SetInputMode(ViewportHandle h, CefInputMode m) => mode = m;
        public CefInputMode InputModeOf(ViewportHandle h) => mode;
        public ViewportHandle CreateViewport(int zOrder) => new(1);
        public void DestroyViewport(ViewportHandle h) { }
        public Browser CreateBrowser() => new();
        public void DestroyBrowser(BrowserHandle h) { }
        public void Assign(ViewportHandle h, BrowserHandle b) { }
        public bool focused => ui && mouse && visible && focus && focusable && pageFocus && mode == CefInputMode.Exclusive;
        public bool released => !ui && !mouse && !visible && !focus && !focusable && !pageFocus && mode == CefInputMode.DisplayOnly;
    }
}
namespace RedDiamond.Coop.Client
{
    public static class Environment { public static long TickCount64 = 30; }
    public class CampaignContracts { }
    public partial class LobbyRpc
    {
        partial void OnLobbyReply(int requestId, bool ok, string payload);
        public int sent;
        public void SendLobbyRequest(int id, string action, string payload) { sent++; }
        public void Respond(int id, bool ok) => OnLobbyReply(id, ok, "{}");
    }
}
