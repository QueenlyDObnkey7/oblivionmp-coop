// Stand-ins for generated RPC dispatch. Exercise the real co-op handlers in both directions.
using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Rpc;

namespace ReadyM.SDK.Attributes
{
    public class RpcHandlersForAttribute : Attribute { public RpcHandlersForAttribute(Type type) {} }
}

namespace ReadyM.Relay.Server.Sdk.Rpc { public record RpcContext(PlayerId Sender); }

namespace ReadyM.Cef
{
    public class CefHost
    {
        public bool Visible = true;
        public bool IsVisible(int view) => Visible;
    }
}

namespace RedDiamond.Coop
{
    public static class RoomIntroContracts {}
}

namespace RedDiamond.Coop.Client
{
    public partial class Lobby
    {
        public bool launched = true, closeRequested, pageNeedsFocus;
        public int? viewport = 1;
        public class Cursor { public bool Held = true; }
        public Cursor cursor = new();
    }

    public partial class RoomIntroRpc
    {
        public List<string> Results = [];
        partial void OnRoomCreation(string nonce, bool prison);
        partial void OnCancelRoomCreation(string nonce);
        public void Receive(string nonce, bool prison) => OnRoomCreation(nonce, prison);
        public void ReceiveCancel(string nonce) => OnCancelRoomCreation(nonce);
        internal void SendRoomCreationClosed(string nonce) => Results.Add(nonce);
    }

    public partial class RoomIntro
    {
        internal void Connect() => Start();
        internal void Disconnect() => Stop();
        internal void Tick() { Update(); menus.Tick(); }
    }
}

namespace RedDiamond.Coop.Server
{
    public partial class RoomIntroRpc
    {
        public List<(PlayerId, string, bool)> Requests = [];
        public List<(PlayerId, string)> Cancellations = [];
        private void SendRoomCreation(PlayerId player, string nonce, bool prison) => Requests.Add((player, nonce, prison));
        private void SendCancelRoomCreation(PlayerId player, string nonce) => Cancellations.Add((player, nonce));
        partial void OnRoomCreationClosed(RpcContext context, string nonce);
        public void Receive(PlayerId from, string nonce) => OnRoomCreationClosed(new(from), nonce);
    }
}
