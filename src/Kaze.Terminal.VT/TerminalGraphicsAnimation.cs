namespace Kaze.Terminal.VT;

internal sealed class TerminalGraphicsAnimation
{
    internal sealed class Frame(byte[] pixels, int gap)
    {
        public byte[] Pixels { get; set; } = pixels;
        public int Gap { get; set; } = gap;
    }

    public List<Frame> Frames { get; } = [];
    public int Current { get; private set; } = 1;
    public int State { get; private set; } = 1;
    public int Loops { get; private set; } = 1;
    public int Completed { get; private set; }
    public long Next { get; private set; } = -1;
    public int Width { get; }
    public int Height { get; }
    public bool Running => this.State != 1;

    public TerminalGraphicsAnimation(int width, int height, byte[] root)
    {
        this.Width = width; this.Height = height;
        this.Frames.Add(new Frame(root, 0));
    }

    public Frame Get(int index) => index > 0 && index <= this.Frames.Count ? this.Frames[index - 1] : throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNotFound, "AnimationFrameNotFound"));

    public int Add(int baseFrame, int gap, int background)
    {
        var data = new byte[this.Width * this.Height * 4];
        if (baseFrame > 0) Array.Copy(this.Get(baseFrame).Pixels, data, data.Length);
        else if (background != 0)
        {
            for (var index = 0; index < data.Length; index += 4)
            {
                data[index] = (byte)(background >> 24); data[index + 1] = (byte)(background >> 16); data[index + 2] = (byte)(background >> 8); data[index + 3] = (byte)background;
            }
        }
        this.Frames.Add(new Frame(data, gap));
        return this.Frames.Count;
    }

    public void Edit(int frame, byte[] pixels, int width, int height, int x, int y, bool replace)
    {
        var target = this.Get(frame);
        var copy = (byte[])target.Pixels.Clone();
        Compose(copy, this.Width, this.Height, pixels, width, height, x, y, 0, 0, width, height, replace);
        target.Pixels = copy;
    }

    public void Compose(int source, int target, int x, int y, int sourceX, int sourceY, int width, int height, bool replace)
    {
        var from = this.Get(source); var to = this.Get(target);
        var columns = width == 0 ? this.Width : width; var rows = height == 0 ? this.Height : height;
        if (x > this.Width - columns || y > this.Height - rows || sourceX > this.Width - columns || sourceY > this.Height - rows) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "AnimationRectangleExceedsImageSize"));
        if (source == target && x < sourceX + columns && sourceX < x + columns && y < sourceY + rows && sourceY < y + rows) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "AnimationRectanglesOverlap"));
        var copy = (byte[])to.Pixels.Clone();
        Compose(copy, this.Width, this.Height, from.Pixels, this.Width, this.Height, x, y, sourceX, sourceY, width, height, replace);
        to.Pixels = copy;
    }

    public void Control(int state, int loops, int current, int frame, int gap, long now)
    {
        if (state > 3) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidAnimationState"));
        if (frame > 0) this.Get(frame);
        if (current > 0) this.Get(current);
        if (frame > 0 && gap != 0) this.Get(frame).Gap = gap;
        if (current > 0) { this.Current = current; this.Next = now; }
        if (loops > 0) this.Loops = loops;
        if (state > 0)
        {
            if (state == 1) this.Completed = 0;
            this.State = state;
            this.Next = now;
        }
    }

    public bool Advance(long now)
    {
        if (!this.Running || this.Frames.Count < 2) return false;
        if (this.Next == -1) this.Next = now;
        var changed = false;
        while (this.Running && this.Current <= this.Frames.Count)
        {
            var gap = this.Get(this.Current).Gap;
            if (gap <= 0) { }
            else if (now < this.Next || now - this.Next < gap) return changed;
            if (this.Current < this.Frames.Count) this.Current++;
            else if (this.State == 2) { this.Next = now; return changed; }
            else
            {
                this.Completed++;
                if (this.Loops != 1 && this.Completed >= this.Loops) { this.State = 1; return changed; }
                this.Current = 1;
            }
            this.Next = now;
            if (this.Get(this.Current).Gap >= 0) changed = true;
        }
        return changed;
    }

    private static void Compose(byte[] target, int targetWidth, int targetHeight, byte[] source, int sourceWidth, int sourceHeight, int x, int y, int sourceX, int sourceY, int width, int height, bool replace)
    {
        if (x < 0 || y < 0 || sourceX < 0 || sourceY < 0 || width < 0 || height < 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidAnimationRectangle"));
        var columns = Math.Min(width > 0 ? width : sourceWidth, Math.Min(sourceWidth - sourceX, targetWidth - x));
        var rows = Math.Min(height > 0 ? height : sourceHeight, Math.Min(sourceHeight - sourceY, targetHeight - y));
        for (var row = 0; row < rows; row++)
        for (var column = 0; column < columns; column++)
        {
            var from = ((sourceY + row) * sourceWidth + sourceX + column) * 4;
            var to = ((y + row) * targetWidth + x + column) * 4;
            if (replace) { target[to] = source[from]; target[to + 1] = source[from + 1]; target[to + 2] = source[from + 2]; target[to + 3] = source[from + 3]; continue; }
            var alpha = source[from + 3]; var inverse = 255 - alpha; var destination = target[to + 3];
            var outAlpha = alpha * 255 + destination * inverse;
            if (outAlpha == 0) continue;
            for (var channel = 0; channel < 3; channel++) target[to + channel] = (byte)((source[from + channel] * alpha * 255 + target[to + channel] * destination * inverse + outAlpha / 2) / outAlpha);
            target[to + 3] = (byte)((outAlpha + 127) / 255);
        }
    }
}
