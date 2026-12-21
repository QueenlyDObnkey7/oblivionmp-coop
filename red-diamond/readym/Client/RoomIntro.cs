using CoopQuestSync.Client;
using OblivionMP.SDK;
using OblivionMpCSharpMod.Input;
using ReadyM.Cef;
using ReadyM.SDK.Attributes;

namespace RedDiamond.Coop.Client
{
    // Only this assembly links the creator to the lobby. A standalone campaign
    // keeps the original CharacterMenus service and its own RPC contracts.
    public sealed partial class Lobby
    {
        internal bool IntroReady(CefHost host) =>
            launched && !closeRequested && !pageNeedsFocus && !cursor.Held &&
            (viewport is not { } view || !host.IsVisible(view));
    }

    [RpcHandlersFor(typeof(RoomIntroContracts))]
    public sealed partial class RoomIntroRpc
    {
        internal event Action<string, bool>? Requested;
        internal event Action<string>? Cancelled;
        partial void OnRoomCreation(string nonce, bool prison) => Requested?.Invoke(nonce, prison);
        partial void OnCancelRoomCreation(string nonce) => Cancelled?.Invoke(nonce);
    }

    [Service]
    public sealed partial class RoomIntro(RoomIntroRpc rpc, Lobby lobby, CefHost cef,
        IPlayers players, IInput input, IUserInterface ui, CharacterMenus menus)
    {
        private string? current;
        // A connection may visit many worlds. A delayed request from A must
        // never reopen the creator, or cancel an active request, while in B.
        private readonly HashSet<Guid> finished = [], cancelled = [];
        private bool inPrison, started;

        private void Start()
        {
            rpc.Requested += Queue;
            rpc.Cancelled += Cancel;
        }

        private void Stop()
        {
            rpc.Requested -= Queue;
            rpc.Cancelled -= Cancel;
            if (current != null) Cancel(current);
            finished.Clear();
            cancelled.Clear();
        }

        private void Queue(string nonce, bool prison)
        {
            if (!Guid.TryParseExact(nonce, "N", out var id) || id == Guid.Empty) return;
            if (cancelled.Contains(id)) return;
            if (finished.Contains(id)) { rpc.SendRoomCreationClosed(nonce); return; }
            if (nonce == current) return;
            if (current != null) Cancel(current);
            current = nonce;
            inPrison = prison;
        }

        private void Cancel(string nonce)
        {
            if (!Guid.TryParseExact(nonce, "N", out var id) || id == Guid.Empty) return;
            cancelled.Add(id);
            if (nonce != current) return;
            current = null;
            started = false;
            menus.CancelRoomCreation(nonce);
        }

        private void Update()
        {
            // The server can confirm arrival before CEF has dismissed the loading
            // screen. Wait for the overlay, cursor and game to agree on input.
            if (current is not { } ticket || started || !lobby.IntroReady(cef) ||
                players.LocalMainCharacter is not { IsValid: true, IsDead: false } ||
                ui.IsCharacterCreatorOpen() || !input.CanApplyInput()) return;
            started = true;
            menus.Campaign(ticket, inPrison, Closed);
        }

        private void Closed(string nonce)
        {
            if (nonce != current || !started) return;
            current = null;
            started = false;
            finished.Add(Guid.ParseExact(nonce, "N"));
            rpc.SendRoomCreationClosed(nonce);
        }
    }
}

namespace CoopQuestSync.Client
{
    public sealed partial class CharacterMenus
    {
        internal void CancelRoomCreation(string nonce)
        {
            if (_ticket == nonce) Stop();
        }
    }
}
