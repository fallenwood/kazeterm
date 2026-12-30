namespace Kaze.Terminal.VT;

using System.IO.Compression;
using System.Text;

public sealed record TerminalImage(int Id, int Number, int Width, int Height, byte[] Pixels);
public sealed record TerminalImagePlacement(
    int Id, int Number, int Placement, int Column, int Row, int Columns, int Rows,
    int X, int Y, int Width, int Height, int Z, int OffsetX = 0, int OffsetY = 0,
    bool Virtual = false, int ParentImageId = 0, int ParentPlacementId = 0, int RelativeX = 0, int RelativeY = 0);

public sealed class TerminalGraphics : IDisposable
{
    public const int MaxImageBytes = 320 * 1024 * 1024;
    private const long MaxAnimationBytes = MaxImageBytes * 5L;
    private readonly Dictionary<int, TerminalImage> images = [];
    private readonly Dictionary<int, TerminalGraphicsAnimation> animations = [];
    private readonly List<TerminalImagePlacement> placements = [];
    private readonly Dictionary<string, string> pendingOptions = [];
    private readonly List<byte> pending = [];
    private readonly bool timerEnabled;
    private float cellWidth = 10;
    private float cellHeight = 20;
    private int historyLimit = 10_000;
    private Timer? timer;
    private int nextId;
    private bool disposed;
    public TerminalGraphics(bool timerEnabled = true) { this.timerEnabled = timerEnabled; }
    public event Action<string>? Response;
    public event Action? Changed;
    public event Action<int>? CursorMove;
    public event Action<int, int>? CursorMoveBy;
    public IReadOnlyList<TerminalImagePlacement> Placements { get { lock (this.placements) return this.placements.ToArray(); } }
    public TerminalImage? Image(int id) { lock (this.placements) return this.images.GetValueOrDefault(id); }
    public int Frame(int id) { lock (this.placements) return this.animations.GetValueOrDefault(id)?.Current ?? 1; }
    public int FrameCount(int id) { lock (this.placements) return this.animations.GetValueOrDefault(id)?.Frames.Count ?? (this.images.ContainsKey(id) ? 1 : 0); }

    internal void SetHistoryLimit(int limit)
    {
        lock (this.placements)
        {
            if (this.historyLimit == limit) return;
            this.historyLimit = limit;
            this.PruneHistory();
        }
    }

    internal void ClearHistory()
    {
        lock (this.placements)
        {
            this.placements.RemoveAll(value => value.Row < 0);
            this.PruneAnonymousImages();
        }
    }

    private void PruneHistory()
    {
        if (this.historyLimit >= 0 && this.placements.Count > 0)
        {
            this.placements.RemoveAll(value => value.Row < -this.historyLimit);
            this.PruneAnonymousImages();
        }
    }

    private void PruneAnonymousImages()
    {
        if (this.images.Count == 0) return;
        // Anonymous IDs are negative and cannot be addressed again by the protocol.
        var ids = this.images.Keys.Where(id => id < 0).Except(this.placements.Select(value => value.Id)).ToArray();
        foreach (var id in ids)
        {
            this.images.Remove(id);
            this.animations.Remove(id);
        }
    }

    public void SetCellSize(float width, float height)
    {
        if (!float.IsFinite(width) || width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (!float.IsFinite(height) || height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        lock (this.placements)
        {
            this.cellWidth = width;
            this.cellHeight = height;
        }
    }

    public void Advance(long now)
    {
        var changed = false;
        lock (this.placements)
        {
            if (this.disposed) return;
            foreach (var (id, animation) in this.animations)
            {
                if (!animation.Advance(now)) continue;
                changed = true;
                var image = this.images.GetValueOrDefault(id);
                if (image is not null) this.images[id] = image with { Pixels = animation.Get(animation.Current).Pixels };
            }
            if (!this.animations.Values.Any(value => value.Running) && this.timer is not null) { this.timer.Dispose(); this.timer = null; }
        }
        if (changed) this.Changed?.Invoke();
    }

    public void AddImagePlacement(int width, int height, byte[] pixels, int column, int row, int columns = 0, int rows = 0, bool moveCursor = true)
    {
        if (Volatile.Read(ref this.disposed) || width <= 0 || height <= 0 || pixels.Length < width * height * 4) return;
        int movedRows;
        lock (this.placements)
        {
            var id = -(++this.nextId);
            this.images[id] = new TerminalImage(id, 0, width, height, pixels);
            var cellCols = columns > 0 ? columns : Math.Max(1, (int)MathF.Ceiling(width / MathF.Max(1, this.cellWidth)));
            var cellRows = rows > 0 ? rows : Math.Max(1, (int)MathF.Ceiling(height / MathF.Max(1, this.cellHeight)));
            this.placements.Add(new TerminalImagePlacement(id, 0, 0, column, row, cellCols, cellRows, 0, 0, width, height, 0));
            movedRows = cellRows;
        }
        if (moveCursor) this.CursorMoveBy?.Invoke(0, movedRows);
        this.Changed?.Invoke();
    }

    public bool TryDecodePng(byte[] data, out int width, out int height, out byte[] pixels)
    {
        try
        {
            pixels = Png(data, out width, out height);
            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or EndOfStreamException)
        {
            width = height = 0;
            pixels = [];
            return false;
        }
    }

    public void Command(string command, int column, int row)
    {
        if (Volatile.Read(ref this.disposed)) return;
        try
        {
            if (command.Length > 16_384) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "GraphicsCommandTooLarge"));
            var split = command.IndexOf(';');
            var header = split < 0 ? command : command[..split];
            var encoded = split < 0 ? string.Empty : command[(split + 1)..];
            if (encoded.Length > 4096) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "ChunkExceeds4096Bytes"));
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in header.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split('=', 2);
                if (pair.Length != 2) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidGraphicsControl"));
                values[pair[0]] = pair[1];
            }
            var action = values.GetValueOrDefault("a") ?? "t";
            if (action == "q" && values.TryGetValue("e", out var feature))
            {
                if (Number(values, "i") == 0) { this.Reply(values, TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "FeatureQueryRequiresAnImageID")); return; }
                if (feature is not ("t" or "T" or "q" or "p" or "d" or "f" or "a" or "c")) { this.Reply(values, TerminalStrings.Protocol(TerminalIds.GraphicsUnsupported, "UnsupportedGraphicsFeature")); return; }
                this.Reply(values, "OK", features: Feature(values, feature)); return;
            }
            if (values.ContainsKey("e")) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "FeatureKeyIsOnlyValidForQueries"));
            var more = values.GetValueOrDefault("m") == "1";
            var continuation = pendingOptions.Count > 0 && (!values.ContainsKey("a") || values.GetValueOrDefault("a") == "f" && pendingOptions.GetValueOrDefault("a") == "f");
            if (continuation)
            {
                if (values.Keys.Any(key => key is not "m" and not "q" and not "a")) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "ContinuationMayOnlySetMOrQ"));
                if (values.TryGetValue("q", out var quiet)) pendingOptions["q"] = quiet;
                action = pendingOptions.GetValueOrDefault("a") ?? "t";
            }
            else
            {
                if (pendingOptions.Count > 0) this.ResetTransfer();
                foreach (var value in values) pendingOptions[value.Key] = value.Value;
            }
            var options = pendingOptions;
            if (action is "a" or "c" && values.ContainsKey("a"))
            {
                if (encoded.Length > 0 || more) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "ThisActionDoesNotAcceptData"));
                if (action == "a") this.Animate(options);
                else this.Compose(options);
                this.Reply(options, "OK");
                this.ResetTransfer();
                return;
            }
            if (action is "d" or "p" && values.ContainsKey("a"))
            {
                if (encoded.Length > 0 || more) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "ThisActionDoesNotAcceptData"));
                if (action == "d") this.Delete(options, column, row);
                else this.Place(options, column, row);
                this.ResetTransfer();
                return;
            }
            if (action is not ("t" or "T" or "q" or "f")) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "UnknownGraphicsAction"));
            var medium = options.GetValueOrDefault("t") ?? "d";
            if (medium is not ("d" or "s" or "f" or "t")) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsUnsupported, "UnsupportedTransmissionMedium"));
            if (medium is "s" or "f" or "t" && more) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "SharedMemoryCannotBeChunked"));
            var decoded = encoded.Length == 0 ? [] : Convert.FromBase64String(encoded);
            if (this.pending.Count + decoded.Length > MaxImageBytes) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "ImageExceedsMemoryQuota"));
            this.pending.AddRange(decoded);
            if (more) return;
            var data = this.pending.ToArray();
            var format = Number(options, "f", 32);
            if (medium == "s")
            {
                var size = Number(options, "S");
                var compressed = options.GetValueOrDefault("o") == "z";
                if (format == 100 && compressed && size == 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "CompressedPNGRequiresS"));
                if (size == 0 && !compressed && format is 24 or 32) size = checked(Number(options, "s") * Number(options, "v") * (format / 8));
                if (size == 0 && format is 24 or 32 && !compressed) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "SharedMemoryTransferRequiresASize"));
                if (format == 100 && compressed) size = 0;
                data = TerminalGraphicsMemory.Read(data, Number(options, "O"), size);
            }
            else if (medium is "f" or "t")
            {
                data = ReadFileMedium(data, Number(options, "O"), Number(options, "S"), deleteAfterRead: medium == "t");
            }
            if (options.GetValueOrDefault("o") == "z")
            {
                using var input = new MemoryStream(data);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = zlib.Read(buffer)) > 0)
                {
                    if (output.Length + read > MaxImageBytes) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "ImageExceedsMemoryQuota"));
                    output.Write(buffer, 0, read);
                }
                data = output.ToArray();
            }
            var id = Number(options, "i");
            var number = Number(options, "I");
            if (id != 0 && number != 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "CannotUseBothImageIdAndNumber"));
            var width = Number(options, "s"); var height = Number(options, "v");
            if (format == 100 && options.GetValueOrDefault("o") == "z" && Number(options, "S") != data.Length) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "IncorrectCompressedImageSize"));
            var pixels = format switch
            {
                32 or 24 when width > 0 && height > 0 => Raw(data, width, height, format),
                100 => Png(data, out width, out height),
                _ => throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsUnsupported, "UnsupportedImageFormat"))
            };
            if (pixels.Length != width * height * 4) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidPixelData"));
            if (action == "f")
            {
                if (id == 0 && number == 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "AnimationFrameRequiresAnImageIDOrNumber"));
                this.Frame(options, pixels, width, height);
                this.Reply(options, "OK", id);
                this.ResetTransfer();
                return;
            }
            if (action == "q" || options.GetValueOrDefault("a") == "q")
            {
                if (id == 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "QueryRequiresAnImageID"));
                this.Reply(options, "OK"); this.ResetTransfer(); return;
            }
            if (id == 0 && number != 0) { id = 1; while (this.images.ContainsKey(id)) id++; }
            if (id == 0) id = --this.nextId;
            if (id < 0 && options.GetValueOrDefault("a") != "T")
            {
                this.Reply(options, "OK", id);
                this.ResetTransfer();
                return;
            }
            var image = new TerminalImage(id, number, width, height, pixels);
            lock (this.placements)
            {
                if (this.disposed) return;
                var existing = this.images.GetValueOrDefault(id);
                long previous = existing?.Pixels.Length ?? 0;
                if (this.StorageBytes() - previous + pixels.Length > MaxImageBytes) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNoSpace, "ImageStorageQuotaExceeded"));
                if (existing is not null) this.placements.RemoveAll(value => value.Id == id);
                this.animations.Remove(id);
                this.images[id] = image;
            }
            if (options.GetValueOrDefault("a") == "T") this.Place(options, column, row, id);
            this.Changed?.Invoke();
            this.Reply(options, "OK", id);
            this.ResetTransfer();
        }
        catch (Exception exception) when (exception is InvalidDataException or FormatException or OverflowException or ArgumentException)
        {
            var message = exception is InvalidDataException ? exception.Message : TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidGraphicsData");
            this.Reply(pendingOptions, message);
            this.ResetTransfer();
        }
    }

    private long StorageBytes() => this.images.Values.Sum(value => (long)value.Pixels.Length);
    private long AnimationBytes() => this.animations.Values.Sum(value => value.Frames.Skip(1).Sum(frame => (long)frame.Pixels.Length));

    private int Resolve(Dictionary<string, string> options)
    {
        var id = Number(options, "i"); var number = Number(options, "I");
        if (id != 0 && number != 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "CannotUseBothImageIdAndNumber"));
        if (id == 0 && number != 0) id = this.images.Values.LastOrDefault(image => image.Number == number)?.Id ?? 0;
        if (id == 0 || !this.images.ContainsKey(id)) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNotFound, "ImageNotFound"));
        return id;
    }

    private void Frame(Dictionary<string, string> options, byte[] pixels, int width, int height)
    {
        lock (this.placements)
        {
            var id = this.Resolve(options);
            var image = this.images[id];
            if (width > image.Width || height > image.Height) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "FrameExceedsImageSize"));
            var frame = Number(options, "r"); var baseFrame = Number(options, "c"); var gap = Number(options, "z");
            var x = Number(options, "x"); var y = Number(options, "y");
            var replace = Number(options, "X") == 1 || Number(options, "C") == 1;
            var background = 0;
            if (options.TryGetValue("Y", out var color))
            {
                if (!uint.TryParse(color, out var value)) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidAnimationBackground"));
                background = unchecked((int)value);
            }
            if (x > image.Width - width || y > image.Height - height) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "FrameRectangleExceedsImageSize"));
            if (!this.animations.TryGetValue(id, out var animation)) animation = new TerminalGraphicsAnimation(image.Width, image.Height, image.Pixels);
            if (frame == 0)
            {
                if (this.AnimationBytes() + image.Pixels.Length > MaxAnimationBytes) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNoSpace, "AnimationStorageQuotaExceeded"));
                if (baseFrame > 0) animation.Get(baseFrame);
                frame = animation.Add(baseFrame, gap == 0 ? 40 : gap, background);
            }
            else
            {
                animation.Get(frame);
                if (gap != 0) animation.Get(frame).Gap = gap;
            }
            animation.Edit(frame, pixels, width, height, x, y, replace);
            this.animations[id] = animation;
            if (frame == animation.Current) this.images[id] = image with { Pixels = animation.Get(frame).Pixels };
            if (animation.Running && animation.State == 2 && animation.Current == frame - 1) animation.Control(2, 0, 0, 0, 0, Environment.TickCount64);
        }
        this.Changed?.Invoke();
    }

    private void Animate(Dictionary<string, string> options)
    {
        lock (this.placements)
        {
            var id = this.Resolve(options); var image = this.images[id];
            if (!this.animations.TryGetValue(id, out var animation)) this.animations[id] = animation = new TerminalGraphicsAnimation(image.Width, image.Height, image.Pixels);
            var now = Environment.TickCount64;
            animation.Control(Number(options, "s"), Number(options, "v"), Number(options, "c"), Number(options, "r"), Number(options, "z"), now);
            this.images[id] = image with { Pixels = animation.Get(animation.Current).Pixels };
            if (this.timerEnabled && animation.Running && this.timer is null) this.timer = new Timer(_ => this.Advance(Environment.TickCount64), null, 10, 10);
        }
        this.Changed?.Invoke();
    }

    private void Compose(Dictionary<string, string> options)
    {
        lock (this.placements)
        {
            var id = this.Resolve(options); var image = this.images[id];
            if (!this.animations.TryGetValue(id, out var animation)) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNotFound, "AnimationFrameNotFound"));
            var target = Number(options, "c"); var source = Number(options, "r");
            if (target == 0 || source == 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "CompositionRequiresSourceAndTargetFrames"));
            animation.Compose(source, target, Number(options, "x"), Number(options, "y"), Number(options, "X"), Number(options, "Y"), Number(options, "w"), Number(options, "h"), Number(options, "C") == 1);
            if (target == animation.Current) this.images[id] = image with { Pixels = animation.Get(target).Pixels };
        }
        this.Changed?.Invoke();
    }

    private void Place(Dictionary<string, string> options, int column, int row, int? explicitId = null)
    {
        var id = explicitId ?? Number(options, "i");
        var number = Number(options, "I");
        if (id == 0 && number == 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNotFound, "ImageNotFound"));
        lock (this.placements)
        {
            if (this.disposed) return;
            if (id == 0 && number != 0) id = this.images.Values.LastOrDefault(image => image.Number == number)?.Id ?? 0;
            if (!this.images.ContainsKey(id)) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNotFound, "ImageNotFound"));
            var placement = Number(options, "p");
            var isVirtual = Number(options, "U") == 1;
            var parentImageId = Number(options, "P");
            var parentPlacementId = Number(options, "Q");
            var relativeX = SignedNumber(options, "H");
            var relativeY = SignedNumber(options, "V");
            if (placement != 0) this.placements.RemoveAll(value => value.Id == id && value.Placement == placement);
            this.placements.Add(new(
                id, number, placement, column, row, Number(options, "c"), Number(options, "r"),
                Number(options, "x"), Number(options, "y"), Number(options, "w"), Number(options, "h"), Number(options, "z"),
                Number(options, "X"), Number(options, "Y"), isVirtual, parentImageId, parentPlacementId, relativeX, relativeY));
        }
        if (Number(options, "U") != 1 && Number(options, "P") == 0 && Number(options, "C") != 1 && options.GetValueOrDefault("a") is "T" or "p")
        {
            var (columns, rows) = this.PlacementSize(options, id);
            if (columns > 0 || rows > 0)
            {
                this.CursorMoveBy?.Invoke(columns, rows);
                if (rows > 0) this.CursorMove?.Invoke(rows);
            }
        }
        if (options.GetValueOrDefault("a") == "p") this.Reply(options, "OK", id);
        this.Changed?.Invoke();
    }

    public TerminalImagePlacement? FindVirtualPlacement(int imageId, int placementId)
    {
        lock (this.placements)
        {
            TerminalImagePlacement? fallback = null;
            for (var i = this.placements.Count - 1; i >= 0; i--)
            {
                var p = this.placements[i];
                if (!p.Virtual || p.Id != imageId) continue;
                if (placementId == 0 || p.Placement == placementId) return p;
                fallback ??= p;
            }
            return fallback;
        }
    }

    public (int Column, int Row) ResolvePosition(TerminalImagePlacement placement)
    {
        if (placement.ParentImageId == 0) return (placement.Column, placement.Row);
        lock (this.placements)
        {
            var visited = 0;
            var col = 0;
            var row = 0;
            var current = placement;
            while (current.ParentImageId != 0 && visited < 16)
            {
                col += current.RelativeX;
                row += current.RelativeY;
                visited++;
                TerminalImagePlacement? parent = null;
                for (var i = this.placements.Count - 1; i >= 0; i--)
                {
                    var candidate = this.placements[i];
                    if (candidate.Id == current.ParentImageId && (current.ParentPlacementId == 0 || candidate.Placement == current.ParentPlacementId))
                    {
                        parent = candidate;
                        break;
                    }
                }
                if (parent is null) return (placement.Column + col, placement.Row + row);
                current = parent;
            }
            return (current.Column + col, current.Row + row);
        }
    }

    private (int Columns, int Rows) PlacementSize(Dictionary<string, string> options, int id)
    {
        var columns = Number(options, "c");
        var rows = Number(options, "r");
        if (columns > 0 && rows > 0) return (columns, rows);
        lock (this.placements)
        {
            if (!this.images.TryGetValue(id, out var image)) return (columns, rows);
            var x = Math.Clamp(Number(options, "x"), 0, image.Width);
            var y = Math.Clamp(Number(options, "y"), 0, image.Height);
            var width = Math.Clamp(Number(options, "w") > 0 ? x + Number(options, "w") : image.Width, 0, image.Width) - x;
            var height = Math.Clamp(Number(options, "h") > 0 ? y + Number(options, "h") : image.Height, 0, image.Height) - y;
            if (columns == 0 && rows == 0)
            {
                return (Cells(width / this.cellWidth), Cells(height / this.cellHeight));
            }
            if (columns == 0)
            {
                return (height > 0 ? Cells((double)width * rows * this.cellHeight / (height * this.cellWidth)) : 0, rows);
            }
            return (columns, width > 0 ? Cells((double)height * columns * this.cellWidth / (width * this.cellHeight)) : 0);
        }
    }

    private static int Cells(double value) => (int)Math.Clamp(Math.Ceiling(value), 0, int.MaxValue);

    private void Delete(Dictionary<string, string> options, int column, int row)
    {
        var selector = options.GetValueOrDefault("d") ?? "a";
        var id = Number(options, "i"); var number = Number(options, "I"); var placement = Number(options, "p");
        lock (this.placements)
        {
            if (selector.Equals("a", StringComparison.OrdinalIgnoreCase)) { this.placements.Clear(); if (selector == "A") { this.images.Clear(); this.animations.Clear(); } }
            else if (selector.Equals("i", StringComparison.OrdinalIgnoreCase))
            {
                this.placements.RemoveAll(value => value.Id == id && (placement == 0 || value.Placement == placement));
                if (selector == "I" && !this.placements.Any(value => value.Id == id)) { this.images.Remove(id); this.animations.Remove(id); }
            }
            else if (selector.Equals("n", StringComparison.OrdinalIgnoreCase))
            {
                this.placements.RemoveAll(value => value.Number == number && (placement == 0 || value.Placement == placement));
                if (selector == "N") foreach (var key in this.images.Values.Where(value => value.Number == number).Select(value => value.Id).ToArray()) { this.images.Remove(key); this.animations.Remove(key); }
            }
            else if (selector.Equals("f", StringComparison.OrdinalIgnoreCase))
            {
                if (id == 0 && number == 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "FrameDeletionRequiresAnImageIDOrNumber"));
                var key = this.Resolve(options);
                if (this.animations.Remove(key, out var animation) && this.images.TryGetValue(key, out var image)) this.images[key] = image with { Pixels = animation.Get(1).Pixels };
            }
            else if (selector.Equals("z", StringComparison.OrdinalIgnoreCase)) this.placements.RemoveAll(value => value.Z == Number(options, "z"));
            else if (selector.Equals("c", StringComparison.OrdinalIgnoreCase)) this.placements.RemoveAll(value => value.Column <= column && value.Row <= row && value.Column + Math.Max(1, value.Columns) > column && value.Row + Math.Max(1, value.Rows) > row);
            else if (selector.Equals("p", StringComparison.OrdinalIgnoreCase) || selector.Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                var x = Number(options, "x") - 1; var y = Number(options, "y") - 1;
                this.placements.RemoveAll(value => value.Column <= x && value.Row <= y && value.Column + Math.Max(1, value.Columns) > x && value.Row + Math.Max(1, value.Rows) > y && (selector.Equals("p", StringComparison.OrdinalIgnoreCase) || value.Z == Number(options, "z")));
            }
            else if (selector.Equals("x", StringComparison.OrdinalIgnoreCase)) this.placements.RemoveAll(value => value.Column == Number(options, "x") - 1);
            else if (selector.Equals("y", StringComparison.OrdinalIgnoreCase)) this.placements.RemoveAll(value => value.Row == Number(options, "y") - 1);
            else if (selector.Equals("r", StringComparison.OrdinalIgnoreCase))
            {
                var first = Number(options, "x"); var last = Number(options, "y");
                this.placements.RemoveAll(value => value.Id >= first && value.Id <= last);
                if (selector == "R") foreach (var key in this.images.Keys.Where(value => value >= first && value <= last).ToArray()) { this.images.Remove(key); this.animations.Remove(key); }
            }
            else throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "UnknownDeletionSelector"));
            this.PruneAnonymousImages();
        }
        this.Changed?.Invoke();
    }

    public void Clear(bool reset = false)
    {
        lock (this.placements)
        {
            if (reset) { this.placements.Clear(); this.images.Clear(); this.animations.Clear(); }
            else
            {
                this.placements.RemoveAll(value => value.Row >= 0);
                this.PruneAnonymousImages();
            }
        }
        this.ResetTransfer();
        this.Changed?.Invoke();
    }

    internal void Reflow(Func<int, int> row)
    {
        lock (this.placements)
        {
            for (var index = 0; index < this.placements.Count; index++)
            {
                var placement = this.placements[index];
                this.placements[index] = placement with { Row = row(placement.Row) };
            }
            this.PruneHistory();
        }
    }

    public void Scroll(int rows)
    {
        lock (this.placements)
        {
            if (rows == 0 || this.placements.Count == 0) return;
            for (var index = 0; index < this.placements.Count; index++)
            {
                var placement = this.placements[index];
                var row = (int)Math.Clamp((long)placement.Row - rows, int.MinValue, int.MaxValue);
                this.placements[index] = placement with { Row = row };
            }
            this.PruneHistory();
        }
    }

    private static int Number(Dictionary<string, string> options, string key, int fallback = 0)
    {
        if (!options.TryGetValue(key, out var value)) return fallback;
        if (!int.TryParse(value, out var number) || number < 0 && key != "z") throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidNumericGraphicsValue"));
        return number;
    }

    private static int SignedNumber(Dictionary<string, string> options, string key, int fallback = 0)
    {
        if (!options.TryGetValue(key, out var value)) return fallback;
        if (!int.TryParse(value, out var number)) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidNumericGraphicsValue"));
        return number;
    }

    private static byte[] ReadFileMedium(byte[] pathBytes, int offset, int size, bool deleteAfterRead)
    {
        var path = Encoding.UTF8.GetString(pathBytes);
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl))
            throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidGraphicsData"));
        if (deleteAfterRead)
        {
            var full = Path.GetFullPath(path);
            var temp = Path.GetFullPath(Path.GetTempPath());
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) && !full.Contains("tty-graphics-protocol", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidGraphicsData"));
        }
        if (!File.Exists(path))
            throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNotFound, "ImageNotFound"));
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (offset < 0 || offset > stream.Length)
                throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidGraphicsData"));
            var remaining = stream.Length - offset;
            var toRead = size > 0 ? Math.Min(size, remaining) : remaining;
            if (toRead > MaxImageBytes)
                throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "ImageExceedsMemoryQuota"));
            stream.Position = offset;
            var result = new byte[toRead];
            stream.ReadExactly(result);
            return result;
        }
        catch (IOException)
        {
            throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidGraphicsData"));
        }
        finally
        {
            if (deleteAfterRead)
            {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void Reply(Dictionary<string, string> options, string message, int resolved = 0, string[]? features = null)
    {
        var quiet = options.TryGetValue("q", out var quietValue) && int.TryParse(quietValue, out var parsedQuiet) ? parsedQuiet : 0;
        if (quiet == 2 || quiet == 1 && message == "OK") return;
        var id = options.TryGetValue("i", out var idValue) && int.TryParse(idValue, out var parsedId) && parsedId > 0 ? parsedId : 0;
        var number = options.TryGetValue("I", out var numberValue) && int.TryParse(numberValue, out var parsedNumber) && parsedNumber > 0 ? parsedNumber : 0;
        var placement = options.TryGetValue("p", out var placementValue) && int.TryParse(placementValue, out var parsedPlacement) && parsedPlacement > 0 ? parsedPlacement : 0;
        if (id == 0 && number == 0) return;
        if (id == 0 && resolved > 0) id = resolved;
        var suffix = features is { Length: > 0 } ? "," + string.Join(",", features) : "";
        this.Response?.Invoke($"\u001b_Gi={id}{(number == 0 ? "" : ",I=" + number)}{(placement == 0 ? "" : ",p=" + placement)}{suffix};{message}\u001b\\");
    }

    private static string[] Feature(Dictionary<string, string> options, string feature)
    {
        var supported = new List<string> { "e=" + feature };
        var keys = feature switch
        {
            "f" => new[] { "f", "t", "s", "v", "S", "O", "o", "x", "y", "c", "r", "z", "X", "Y", "C" },
            "a" => ["s", "v", "r", "z", "c"],
            "c" => ["c", "r", "x", "y", "w", "h", "X", "Y", "C"],
            "t" or "T" => ["f", "t", "s", "v", "S", "O", "o", "N", "c", "r", "x", "y", "w", "h", "X", "Y", "C", "z", "U", "P", "Q", "H", "V"],
            "p" => ["c", "r", "x", "y", "w", "h", "X", "Y", "C", "z", "U", "P", "Q", "H", "V"],
            "d" => ["d", "p", "x", "y", "z"],
            _ => ["f", "t", "s", "v", "S", "O", "o"]
        };
        foreach (var key in keys)
        {
            if (!options.TryGetValue(key, out var value)) continue;
            if (key == "Y" && feature == "f")
            {
                if (uint.TryParse(value, out var color) && color != 0) supported.Add(key + "=" + color);
                continue;
            }
            var valid = key switch
            {
                "f" => value is "24" or "100",
                "t" => value is "s" or "f" or "t",
                "o" => value == "z",
                "d" => value is "A" or "i" or "I" or "n" or "N" or "c" or "C" or "f" or "F" or "p" or "P" or "q" or "Q" or "r" or "R" or "x" or "X" or "y" or "Y" or "z" or "Z",
                "s" when feature == "a" => value is "1" or "2" or "3",
                "v" when feature == "a" => int.TryParse(value, out var loops) && loops > 1,
                "X" when feature == "f" => value == "1",
                "C" or "U" => value == "1",
                "z" or "H" or "V" => int.TryParse(value, out var signed) && signed != 0,
                _ => int.TryParse(value, out var number) && number > 0
            };
            if (valid) supported.Add(key + "=" + value);
        }
        return [.. supported];
    }

    private void ResetTransfer()
    {
        this.pending.Clear();
        if (this.pending.Capacity > 4096) this.pending.Capacity = 0;
        this.pendingOptions.Clear();
    }

    public void Dispose()
    {
        lock (this.placements)
        {
            if (this.disposed) return;
            this.disposed = true;
            this.timer?.Dispose();
            this.timer = null;
            this.placements.Clear();
            this.images.Clear();
            this.animations.Clear();
            this.ResetTransfer();
        }
    }

    private static byte[] Raw(byte[] data, int width, int height, int format)
    {
        if ((long)width * height * 4 > MaxImageBytes || data.Length != (long)width * height * (format / 8)) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidRawImageSize"));
        var output = new byte[width * height * 4];
        for (var index = 0; index < width * height; index++)
        {
            var source = index * (format / 8);
            output[index * 4] = data[source]; output[index * 4 + 1] = data[source + 1]; output[index * 4 + 2] = data[source + 2]; output[index * 4 + 3] = format == 32 ? data[source + 3] : (byte)255;
        }
        return output;
    }

    private static byte[] Png(byte[] data, out int width, out int height)
    {
        if (data.Length < 33 || data[0] != 137 || data[1] != 80 || data[2] != 78 || data[3] != 71) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidPng"));
        width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16, 4));
        height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20, 4));
        if (width <= 0 || height <= 0 || (long)width * height * 4 > MaxImageBytes) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "InvalidPNGSize"));
        var position = 8;
        var palette = Array.Empty<byte>();
        var compressed = new List<byte>();
        var bitDepth = data[24]; var color = data[25];
        var interlace = data[28];
        if (interlace != 0 || bitDepth != 8 || color is not (0 or 2 or 3 or 4 or 6)) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsUnsupported, "UnsupportedPNGEncoding"));
        while (position + 12 <= data.Length)
        {
            var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(position, 4));
            if (length < 0 || position + 12L + length > data.Length) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidPNGChunk"));
            var type = Encoding.ASCII.GetString(data, position + 4, 4);
            if (type == "PLTE") palette = data[(position + 8)..(position + 8 + length)];
            if (type == "IDAT") compressed.AddRange(data.AsSpan(position + 8, length));
            if (type == "IEND") break;
            position += length + 12;
        }
        if (compressed.Count < 2) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "PNGHasNoImageData"));
        using var input = new MemoryStream([.. compressed]);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        var channels = color switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        var stride = width * channels;
        var output = new byte[width * height * 4];
        var current = new byte[stride]; var previous = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var filter = zlib.ReadByte();
            if (filter < 0 || filter > 4) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidPNGFilter"));
            zlib.ReadExactly(current);
            for (var x = 0; x < stride; x++)
            {
                var left = x >= channels ? current[x - channels] : 0; var above = previous[x]; var upperLeft = x >= channels ? previous[x - channels] : 0;
                var predictor = filter switch { 1 => left, 2 => above, 3 => (left + above) / 2, 4 => Paeth(left, above, upperLeft), _ => 0 };
                current[x] = (byte)(current[x] + predictor);
            }
            for (var x = 0; x < width; x++)
            {
                var source = x * channels; var target = (y * width + x) * 4;
                if (color == 3)
                {
                    var index = current[source] * 3;
                    if (index + 2 >= palette.Length) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidPNGPalette"));
                    output[target] = palette[index]; output[target + 1] = palette[index + 1]; output[target + 2] = palette[index + 2]; output[target + 3] = (byte)255;
                }
                else
                {
                    output[target] = current[source]; output[target + 1] = color is 0 or 4 ? current[source] : current[source + 1];
                    output[target + 2] = color is 0 or 4 ? current[source] : current[source + 2];
                    output[target + 3] = color is 4 or 6 ? current[source + channels - 1] : (byte)255;
                }
            }
            (current, previous) = (previous, current);
        }
        return output;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c; var pa = Math.Abs(p - a); var pb = Math.Abs(p - b); var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
