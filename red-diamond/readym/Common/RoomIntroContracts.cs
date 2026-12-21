using ReadyM.SDK.Attributes;

namespace RedDiamond.Coop;

[RpcContracts]
public static partial class RoomIntroContracts
{
    [ServerToClient] public static partial void RoomCreation(string nonce, bool prison);
    [ServerToClient] public static partial void CancelRoomCreation(string nonce);
    [ClientToServer] public static partial void RoomCreationClosed(string nonce);
}
