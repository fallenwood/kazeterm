namespace Kaze.Terminal.UI;

using SkiaSharp;

/// <summary>
/// Compiles and applies custom Skia Runtime Shader (SkSL / GLSL-like) post-processing effects
/// over the rendered terminal viewport, supporting standard uniforms:
/// <c>uniform shader iChannel0</c> (terminal frame), <c>uniform float2 iResolution</c>, and <c>uniform float iTime</c>.
/// </summary>
public sealed class TerminalPostProcessShader : IDisposable
{
    private string? sourcePathOrCode;
    private DateTime lastWriteUtc;
    private SKRuntimeEffect? effect;
    private string? lastError;

    public bool IsActive => this.effect is not null;
    public string? LastError => this.lastError;
    internal int Revision { get; private set; }

    /// <summary>
    /// Configures the shader from either a file path or inline SkSL source code (if it contains "main(").
    /// Passing null or empty disables post-processing.
    /// </summary>
    public bool Configure(string? pathOrSource)
    {
        if (string.IsNullOrWhiteSpace(pathOrSource))
        {
            this.Clear();
            return true;
        }

        var trimmed = pathOrSource.Trim();
        var isInline = trimmed.Contains("main(", StringComparison.Ordinal);
        if (!isInline)
        {
            if (!File.Exists(trimmed))
            {
                if (string.Equals(this.sourcePathOrCode, trimmed, StringComparison.Ordinal) && this.lastError is not null) return false;
                this.Clear();
                this.sourcePathOrCode = trimmed;
                this.lastError = $"Shader file not found: {trimmed}";
                this.Revision++;
                return false;
            }
            var writeTime = File.GetLastWriteTimeUtc(trimmed);
            if (string.Equals(this.sourcePathOrCode, trimmed, StringComparison.Ordinal) && this.lastWriteUtc == writeTime && (this.effect is not null || this.lastError is not null))
                return this.effect is not null;
            this.lastWriteUtc = writeTime;
            return this.Compile(trimmed, File.ReadAllText(trimmed));
        }

        if (string.Equals(this.sourcePathOrCode, trimmed, StringComparison.Ordinal) && (this.effect is not null || this.lastError is not null))
            return this.effect is not null;
        return this.Compile(trimmed, trimmed);
    }

    private bool Compile(string key, string source)
    {
        this.Clear();
        this.sourcePathOrCode = key;
        this.Revision++;
        var compiled = SKRuntimeEffect.CreateShader(source, out var error);
        if (compiled is null)
        {
            this.lastError = string.IsNullOrWhiteSpace(error) ? "Failed to compile custom shader." : error;
            return false;
        }
        this.effect = compiled;
        this.lastError = null;
        return true;
    }

    /// <summary>
    /// Applies the compiled shader to <paramref name="sourceImage"/> and draws the result into <paramref name="targetCanvas"/>.
    /// </summary>
    public bool Draw(SKCanvas targetCanvas, SKImage sourceImage, SKRect destination, float timeSeconds)
    {
        if (this.effect is null) return false;
        using var inputShader = sourceImage.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
        using var uniforms = new SKRuntimeEffectUniforms(this.effect);
        foreach (var name in this.effect.Uniforms)
        {
            if (name is "iResolution" or "u_resolution" or "resolution")
                uniforms[name] = new[] { destination.Width, destination.Height };
            else if (name is "iTime" or "u_time" or "time")
                uniforms[name] = timeSeconds;
        }
        using var children = new SKRuntimeEffectChildren(this.effect);
        foreach (var childName in this.effect.Children)
        {
            children[childName] = inputShader;
        }
        using var shader = this.effect.ToShader(uniforms, children);
        if (shader is null) return false;
        using var paint = new SKPaint { Shader = shader };
        targetCanvas.Save();
        targetCanvas.Translate(destination.Left, destination.Top);
        targetCanvas.DrawRect(0, 0, destination.Width, destination.Height, paint);
        targetCanvas.Restore();
        return true;
    }

    public void Clear()
    {
        if (this.effect is null && this.sourcePathOrCode is null && this.lastError is null) return;
        this.Revision++;
        this.effect?.Dispose();
        this.effect = null;
        this.sourcePathOrCode = null;
        this.lastError = null;
        this.lastWriteUtc = default;
    }

    public void Dispose() => this.Clear();
}
