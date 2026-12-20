namespace RedDiamond.Coop.Client;

// Track requests separately because a native call may throw after changing state.
internal sealed class LobbyCursor(Action<bool> setUi, Action<bool> setCursor, Action<Exception> onError)
{
    private bool uiRequested, cursorRequested;
    public bool Held { get; private set; }

    public bool TryAcquire(bool gameHasInput)
    {
        if (Held) return true;
        if (!gameHasInput) return false;
        try
        {
            uiRequested = true;
            setUi(true);
            cursorRequested = true;
            setCursor(true);
            Held = true;
            return true;
        }
        catch (Exception ex)
        {
            Release();
            onError(ex);
            return false;
        }
    }

    public bool Maintain()
    {
        if (!Held) return false;
        try
        {
            setCursor(true);
            return true;
        }
        catch (Exception ex)
        {
            Release();
            onError(ex);
            return false;
        }
    }

    public void Release()
    {
        Held = false;
        if (cursorRequested)
        {
            cursorRequested = false;
            try { setCursor(false); }
            catch (Exception ex) { onError(ex); }
        }
        if (uiRequested)
        {
            uiRequested = false;
            try { setUi(false); }
            catch (Exception ex) { onError(ex); }
        }
    }
}
