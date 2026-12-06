using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;
namespace RedDiamond.Coop.Server;
[RpcHandlersFor(typeof(CampaignContracts))]
public sealed partial class LobbyRpc(CampaignService campaigns)
{
    partial void OnLobbyRequest(RpcContext context,int requestId,string action,string payload)
    {
        var result=campaigns.Handle(context.Sender,action,payload);
        SendLobbyReply(context.Sender,requestId,result.Ok,result.Payload);
    }
}
