namespace Kaze.Rendering;

internal enum GraphicsBackend
{
    D3D12,
    Wgpu
}

internal static class GraphicsBackendOptions
{
    internal static GraphicsBackend Resolve(string? value, bool windows, string? invalid = null, string? unsupported = null)
    {
        if (string.IsNullOrWhiteSpace(value)) return windows ? GraphicsBackend.D3D12 : GraphicsBackend.Wgpu;
        if (value.Equals("wgpu", StringComparison.OrdinalIgnoreCase)) return GraphicsBackend.Wgpu;
        if (value.Equals("d3d12", StringComparison.OrdinalIgnoreCase) || value.Equals("directx12", StringComparison.OrdinalIgnoreCase) || value.Equals("direct3d12", StringComparison.OrdinalIgnoreCase))
        {
            if (windows) return GraphicsBackend.D3D12;
            throw new ArgumentException(unsupported ?? "Non-Windows platforms only support the 'wgpu' rendering backend.");
        }
        if (!windows) throw new ArgumentException(unsupported ?? "Non-Windows platforms only support the 'wgpu' rendering backend.");
        throw new ArgumentException(invalid ?? "Unknown rendering backend. Expected 'd3d12', 'directx12', or 'wgpu'.");
    }
}
