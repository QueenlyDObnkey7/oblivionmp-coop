using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;

namespace RedDiamond.Coop.Server;

[RpcHandlersFor(typeof(RoomIntroContracts))]
public sealed partial class RoomIntroRpc
{
    // The room coordinator owns the live ticket and checks membership, dimension
    // and body location before dispatch and again when processing Finished.
    internal event Action<PlayerId, string>? Finished;

    internal void Begin(PlayerId player, string nonce, bool prison)
        => SendRoomCreation(player, nonce, prison);

    internal void Cancel(PlayerId player, string nonce)
        => SendCancelRoomCreation(player, nonce);

    partial void OnRoomCreationClosed(RpcContext context, string nonce)
    {
        if (Guid.TryParseExact(nonce, "N", out var id) && id != Guid.Empty)
            Finished?.Invoke(context.Sender, nonce);
    }
}
