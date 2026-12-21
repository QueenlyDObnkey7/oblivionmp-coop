using CoopQuestSync.Common;
using ReadyM.Api.Idents;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;

namespace CoopQuestSync.Server;

/// <summary>
/// Server side of <see cref="CoopRpcContracts"/>. The Send methods are generated; requests from players are passed
/// on as events, so the services that answer them do not depend on this class and the other way round.
/// </summary>
[RpcHandlersFor(typeof(CoopRpcContracts))]
public sealed partial class CoopRpc
{
    public event Action<PlayerId, string>? CreationFinished;
    partial void OnCreationFinished(RpcContext context, string ticket) =>
        CreationFinished?.Invoke(context.Sender, ticket);

    public event Action<PlayerId>? ReviveRequested;
    public event Action<PlayerId>? GiveUpRequested;
    public event Action<PlayerId>? FollowToggled;
    public event Action<PlayerId>? JoinRequested;
    public event Action<PlayerId>? GotoRequested;
    public event Action<PlayerId>? RebornLoaded;
    public event Action<PlayerId, string>? MenuKindReported;
    public event Action<PlayerId, string>? TextLanguageReported;
    public event Action<PlayerId, string>? TextFoundReceived;

    partial void OnTextLanguage(RpcContext context, string language) => TextLanguageReported?.Invoke(context.Sender, language);

    partial void OnTextFound(RpcContext context, string json) => TextFoundReceived?.Invoke(context.Sender, json);

    /// <summary>
    /// Asked first when the join key comes in: true when it was taken (a teammate asked to come, and this accepts), so
    /// the conversation join doesn't run as well.
    /// </summary>
    public Func<PlayerId, bool>? JoinTaken;

    /// <summary>Asked before <see cref="JoinTaken"/>: true when the key agreed to a teammate's wait or sleep (<see cref="RestVote"/>).</summary>
    public Func<PlayerId, bool>? VoteTaken;

    partial void OnJoinTalker(RpcContext context)
    {
        if (VoteTaken?.Invoke(context.Sender) == true)
            return;
        if (JoinTaken?.Invoke(context.Sender) == true)
            return;
        JoinRequested?.Invoke(context.Sender);
    }

    partial void OnTravelToFriend(RpcContext context) => GotoRequested?.Invoke(context.Sender);

    partial void OnRebirthLoaded(RpcContext context) => RebornLoaded?.Invoke(context.Sender);

    partial void OnMenuKind(RpcContext context, string kind) => MenuKindReported?.Invoke(context.Sender, kind);

    partial void OnToggleFollow(RpcContext context) => FollowToggled?.Invoke(context.Sender);

    partial void OnReviveNearest(RpcContext context) => ReviveRequested?.Invoke(context.Sender);

    partial void OnGiveUp(RpcContext context) => GiveUpRequested?.Invoke(context.Sender);
}
