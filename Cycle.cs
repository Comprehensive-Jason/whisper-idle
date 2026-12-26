// Times are monotonic milliseconds. No dictation content enters this class.
internal sealed class Cycle {
    public bool Held, Waiting, History, Paste;
    long released, quiet;
    uint baseline;
    public void Cancel() { Held = Waiting = History = Paste = false; }
    public void Down(bool toggle) {
        if (Held) return;
        Cancel();
        Held = !toggle;
    }
    public void Up(long now, uint sequence) {
        if (!Held) return;
        Held = false;
        Waiting = true;
        released = quiet = now;
        baseline = sequence;
    }
    public void Completed(long now) {
        if (Waiting) { History = true; quiet = now; }
    }
    public bool Ready(long now, uint sequence, bool unsafeToPause) {
        if (!Waiting) return false;
        if (unsafeToPause || now - released >= 90000) { Cancel(); return false; }
        if (sequence != baseline) {
            if (baseline != 0 && sequence != 0) Paste = true;
            baseline = sequence;
            quiet = now;
        }
        if (!History || !Paste || now - quiet < 10000) return false;
        Cancel();
        return true;
    }
}