using OblivionMP.SDK;
using OblivionMpCSharpMod.Input;
using ReadyM.Cef;
using ReadyM.Cef.Rpc;
using ReadyM.SDK.Attributes;
namespace RedDiamond.Coop.Client;
[RpcHandlersFor(typeof(CampaignContracts))]
public sealed partial class LobbyRpc
{
    internal event Action<int,bool,string>? Reply;
    partial void OnLobbyReply(int requestId,bool ok,string payload) => Reply?.Invoke(requestId,ok,payload);
}
[Service]
public sealed partial class Lobby(CefHost cef,IPlayers players,IInput input,LobbyRpc rpc)
{
    private ViewportHandle? viewport;
    private BrowserHandle? page;
    private bool launched;
    private void Start()
    {
        cef.RegisterFolder("reddiamond-coop",Path.Combine(Path.GetDirectoryName(typeof(Lobby).Assembly.Location)!,"web"));
        rpc.Reply+=Reply;
        input.RegisterKeyBind(ModifierKeys.Alt,Key.L,Toggle);
    }
    private void Update()
    {
        if (!launched && players.LocalMainCharacter is not null)
        {
            launched=true;
            Toggle();
        }
    }
    private void Stop()
    {
        rpc.Reply-=Reply;
        if (viewport is { } view) { cef.SetFocused(view,false); cef.DestroyViewport(view); }
        if (page is { } browser) cef.DestroyBrowser(browser);
        cef.Unregister("reddiamond-coop");
    }
    private void Toggle()
    {
        if (players.LocalMainCharacter is null) return;
        if (viewport is not { } view)
        {
            view=cef.CreateViewport(zOrder:120);
            viewport=view;
            var browser=cef.CreateBrowser();
            page=browser.Handle;
            cef.Assign(view,browser.Handle);
            browser.Navigate("readym://reddiamond-coop/");
        }
        var visible=!cef.IsVisible(view);
        cef.SetVisible(view,visible);
        cef.SetFocused(view,visible);
    }
    [ReceiveFromCef]
    private void OnCampaignRequest(BrowserHandle sender,int requestId,string action,string payload)
    {
        if (page==sender && viewport is { } view && cef.IsVisible(view))
            rpc.SendLobbyRequest(requestId,action,payload);
    }
    [ReceiveFromCef]
    private void OnCampaignEntered(BrowserHandle sender)
    {
        if(page==sender && viewport is { } view)
        {
            cef.SetFocused(view,false);
            cef.SetVisible(view,false);
        }
    }
    private void Reply(int requestId,bool ok,string payload)
    {
        if(page is { } browser) SendCampaignReply(browser,requestId,ok,payload);
    }
    [SendToCef]
    public partial void SendCampaignReply(BrowserHandle browser,int requestId,bool ok,string payload);
}
