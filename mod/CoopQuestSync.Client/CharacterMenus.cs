using Microsoft.Extensions.Logging;
using OblivionMP.SDK;
using OblivionMP.SDK.Archetypes.Extensions;
using OblivionMpCSharpMod;
using OblivionMpCSharpMod.Input;
using ReadyM.SDK.Attributes;

namespace CoopQuestSync.Client;

/// <summary>Open the game's own character menus. Only the first race menu belongs in the prison.
/// The vanilla tutorial asks for birthsign and class later. Sewer arrivals need all three menus.</summary>
[Service]
public sealed partial class CharacterMenus(IPlayers players, IInput input, IUserInterface ui, ILogger logger)
{
    private static readonly string[] Names = ["race", "class", "birthsign"];
    private int _step = -1, _last, _tries;
    private float _timer;
    private bool _asked, _seen, _playOpening, _playing;
    private string? _ticket, _completed;
    private Action<string>? _ack;
    private IDisposable? _skipBind;
    private long _skipAfter;
    private bool _skipping;

    public void Request(bool raceOnly = false) => Begin(raceOnly, null, null);

    public void Campaign(string ticket, bool prison, Action<string> acknowledge)
    {
        if (!Guid.TryParseExact(ticket, "N", out _)) return;
        if (ticket == _completed) { acknowledge(ticket); return; }
        Begin(prison, ticket, acknowledge);
    }

    private void Begin(bool raceOnly, string? ticket, Action<string>? acknowledge)
    {
        if (_step >= 0) return; // A repeated request must never reset an open menu.
        _ticket = ticket;
        _ack = acknowledge;
        _step = _tries = 0;
        _last = raceOnly ? 0 : Names.Length - 1;
        _timer = 0;
        _asked = _seen = _playing = false;
        _playOpening = raceOnly && ticket != null;
    }

    private void EndFilm()
    {
        if (!_playing) return;
        _playing = _skipping = false;
        _skipAfter = 0;
        try { _skipBind?.Dispose(); }
        catch (Exception ex) { logger.LogWarning("[QuestSync] Couldn't release the film key: {Message}", ex.Message); }
        finally { _skipBind = null; OpeningFilm.Stop(); }
    }

    private void Stop()
    {
        EndFilm();
        _playOpening = false;
        _step = -1;
        _ticket = _completed = null;
        _ack = null;
    }

    private void Update()
    {
        if (_step < 0) return;
        if (players.LocalMainCharacter is not { IsValid: true } me)
        {
            // A load can hide the UI without confirming any choice.
            EndFilm();
            _asked = _seen = false;
            _timer = 0;
            return;
        }
        if (_playing)
        {
            if (!_skipping && !OpeningFilm.Finished)
            {
                // A polled key does not suppress gameplay, so avoid binding Jump or grabbing global UI focus.
                if (OpeningFilm.Playing && _skipAfter == 0)
                {
                    _skipAfter = Environment.TickCount64 + 1000;
                    try
                    {
                        _skipBind = input.RegisterKeyBind(Key.RETURN, () =>
                        {
                            if (_playing && Environment.TickCount64 >= _skipAfter) _skipping = true;
                        }, KeySource.Polled);
                    }
                    catch (Exception ex) { logger.LogWarning("[QuestSync] Skip unavailable: {Message}", ex.Message); }
                }
                return;
            }
            EndFilm();
            _timer = 0;
        }
        var dt = Math.Clamp(Time.DeltaTime, 0f, .25f);
        if (ui.IsCharacterCreatorOpen())
        {
            // The creator may already have been opened by the game.
            _seen = true;
            _playOpening = false;
            _timer = 0;
            return;
        }
        if (_seen)
        {
            if (!input.CanApplyInput()) { _timer = 0; return; }
            _timer += dt;
            if (_timer < .35f) return;
            _timer = 0;
            _seen = _asked = false;
            _tries = 0;
            if (++_step <= _last) return;
            _step = -1;
            if (_ticket is { } ticket)
            {
                _completed = ticket;
                _ack?.Invoke(ticket);
            }
            else if (_last == Names.Length - 1)
                ui.ShowMessage("Your character is ready.", MessagePosition.Center, 5f);
            _ticket = null;
            _ack = null;
            logger.LogInformation("[QuestSync] Native character menus closed.");
            return;
        }
        if (_asked)
        {
            // IsCharacterCreatorOpen may lag the request. Never advance on a timeout.
            _timer += dt;
            if (_timer < 6f) return;
            _asked = false;
            _timer = 0;
            if (_tries >= 3)
            {
                logger.LogWarning("[QuestSync] Could not open {Menu}. Leaving creation pending.", Names[_step]);
                _step = -1;
                ui.ShowMessage("Character creation didn't open. Reconnect to try again.", MessagePosition.Center, 7f);
            }
            return;
        }
        if (!input.CanApplyInput()) { _timer = 0; return; }
        _timer += dt;
        if (_timer < (_ticket != null ? .55f : 2f)) return;
        if (_playOpening)
        {
            _playOpening = false;
            _playing = OpeningFilm.Begin();
            if (_playing) { _timer = 0; return; }
        }
        _asked = true;
        _tries++;
        _timer = 0;
        switch (_step)
        {
            case 0: me.OpenCharacterCreator(); break;
            case 1: me.OpenClassMenu(); break;
            default: me.OpenBirthSignMenu(); break;
        }
        logger.LogInformation("[QuestSync] Requested native {Menu} menu.", Names[_step]);
    }
}
