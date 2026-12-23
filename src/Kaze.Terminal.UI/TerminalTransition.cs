namespace Kaze.Terminal.UI;

public sealed class TerminalTransition(float initial, int duration)
{
    private float from = initial;
    private long started;

    public float Value { get; private set; } = initial;
    public float Target { get; private set; } = initial;
    public bool Running { get; private set; }

    public void Reset(float value)
    {
        this.Value = this.Target = this.from = value;
        this.Running = false;
    }

    public void Set(float target, long now, bool animate = true)
    {
        if (target == this.Target)
        {
            if (!animate && this.Running) this.Reset(target);
            return;
        }
        if (!animate || duration <= 0 || !float.IsFinite(this.Value) || !float.IsFinite(target))
        {
            this.Reset(target);
            return;
        }
        this.Advance(now);
        if (target == this.Target) return;
        this.from = this.Value;
        this.Target = target;
        this.started = now;
        this.Running = true;
    }

    public float Advance(long now)
    {
        if (!this.Running) return this.Value;
        var progress = Math.Clamp((now - this.started) / (float)Math.Max(1, duration), 0, 1);
        if (progress >= 1) { this.Reset(this.Target); return this.Value; }
        var inverse = 1 - progress;
        this.Value = this.from + (this.Target - this.from) * (1 - inverse * inverse * inverse);
        return this.Value;
    }
}
