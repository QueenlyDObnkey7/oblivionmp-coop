using ReadyM.SDK.Attributes;
namespace RedDiamond.Coop;
[RpcContracts]
public static partial class CampaignContracts
{
    [ClientToServer] public static partial void LobbyRequest(int requestId, string action, string payload);
    [ServerToClient] public static partial void LobbyReply(int requestId, bool ok, string payload);
}
