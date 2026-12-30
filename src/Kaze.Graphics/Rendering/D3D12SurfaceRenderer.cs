namespace Kaze.Rendering;

using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;
using SkiaSharp;

public sealed unsafe class D3D12SurfaceRenderer : ISurfaceRenderer
{
    public const uint ShutdownFenceMilliseconds = 250;
    private const int FrameCount = 2;
    private const uint Infinite = 0xffffffff;

    private readonly D3D12 d3d12;
    private readonly DXGI dxgi;
    private ComPtr<IDXGIAdapter1> adapter;
    private ComPtr<ID3D12Device> device;
    private ComPtr<ID3D12CommandQueue> commandQueue;
    private readonly ComPtr<ID3D12CommandAllocator>[] preCommandAllocators = new ComPtr<ID3D12CommandAllocator>[FrameCount];
    private readonly ComPtr<ID3D12GraphicsCommandList>[] preCommandLists = new ComPtr<ID3D12GraphicsCommandList>[FrameCount];
    private readonly ComPtr<ID3D12CommandAllocator>[] commandAllocators = new ComPtr<ID3D12CommandAllocator>[FrameCount];
    private readonly ComPtr<ID3D12GraphicsCommandList>[] commandLists = new ComPtr<ID3D12GraphicsCommandList>[FrameCount];
    private readonly ComPtr<ID3D12Resource>[] uploadBuffers = new ComPtr<ID3D12Resource>[FrameCount];
    private readonly void*[] mappedUploads = new void*[FrameCount];
    private readonly PlacedSubresourceFootprint[] footprints = new PlacedSubresourceFootprint[FrameCount];
    private readonly ulong[] fenceValues = new ulong[FrameCount];
    private readonly SurfaceDamage[] damage = [new(), new()];
    private ComPtr<ID3D12Fence> fence;
    private nint fenceEvent;
    private ComPtr<IDXGIFactory2> factory;
    private ComPtr<IDXGISwapChain1> swapChain1;
    private ComPtr<IDXGISwapChain3> swapChain;
    private WindowsDirectComposition? composition;
    private GRContext? grContext;
    private readonly ComPtr<ID3D12Resource>[] gpuBackBuffers = new ComPtr<ID3D12Resource>[FrameCount];
    private readonly GRBackendRenderTarget?[] gpuRenderTargets = new GRBackendRenderTarget?[FrameCount];
    private readonly SKSurface?[] gpuSurfaces = new SKSurface?[FrameCount];
    private uint uploadWidth;
    private uint uploadHeight;
    private uint framebufferWidth;
    private uint framebufferHeight;
    private ulong fenceValue;
    private bool disposed;

    public bool SupportsTransparency => this.composition is not null;
    public bool SupportsDirectCanvas => this.grContext is not null && !this.grContext.IsAbandoned;
    public SKColorType BitmapColorType => SKColorType.Bgra8888;

    public D3D12SurfaceRenderer(nint windowHandle, int width, int height)
    {
        this.framebufferWidth = (uint)Math.Max(1, width);
        this.framebufferHeight = (uint)Math.Max(1, height);
        this.d3d12 = D3D12.GetApi();
#pragma warning disable CS0618
        this.dxgi = DXGI.GetApi();
#pragma warning restore CS0618
        try { this.Initialize(windowHandle); }
        catch
        {
            this.Dispose();
            throw;
        }
    }

    public bool Draw(int framebufferWidth, int framebufferHeight, Action<SKCanvas> draw)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        if (!this.SupportsDirectCanvas) return false;
        framebufferWidth = Math.Max(1, framebufferWidth);
        framebufferHeight = Math.Max(1, framebufferHeight);
        this.EnsureSwapChainSize((uint)framebufferWidth, (uint)framebufferHeight);
        this.EnsureGpuSurfaces();

        var frameIndex = (int)this.swapChain.Get().GetCurrentBackBufferIndex();
        var surface = this.gpuSurfaces[frameIndex];
        if (surface is null) return false;

        this.WaitForFrame(frameIndex);
        var backBufferPointer = *this.gpuBackBuffers[frameIndex].GetAddressOf();
        // Transition back buffer Present -> RenderTarget before handing it to Skia so Skia's tracked RenderTarget state stays valid across frames.
        ThrowIfFailed(this.preCommandAllocators[frameIndex].Get().Reset());
        ThrowIfFailed(this.preCommandLists[frameIndex].Get().Reset(this.preCommandAllocators[frameIndex], default(ComPtr<ID3D12PipelineState>)));
        var toRenderTarget = CreateBarrier(backBufferPointer, ResourceStates.Present, ResourceStates.RenderTarget);
        this.preCommandLists[frameIndex].Get().ResourceBarrier(1, &toRenderTarget);
        ThrowIfFailed(this.preCommandLists[frameIndex].Get().Close());
        var preCommandList = (ID3D12CommandList*)*this.preCommandLists[frameIndex].GetAddressOf();
        this.commandQueue.Get().ExecuteCommandLists(1, &preCommandList);

        draw(surface.Canvas);
        surface.Flush(submit: true, synchronous: false);
        this.grContext!.Submit(synchronous: false);

        // Transition back buffer RenderTarget -> Present for flip presentation.
        ThrowIfFailed(this.commandAllocators[frameIndex].Get().Reset());
        ThrowIfFailed(this.commandLists[frameIndex].Get().Reset(this.commandAllocators[frameIndex], default(ComPtr<ID3D12PipelineState>)));
        var toPresent = CreateBarrier(backBufferPointer, ResourceStates.RenderTarget, ResourceStates.Present);
        this.commandLists[frameIndex].Get().ResourceBarrier(1, &toPresent);
        ThrowIfFailed(this.commandLists[frameIndex].Get().Close());
        var postCommandList = (ID3D12CommandList*)*this.commandLists[frameIndex].GetAddressOf();
        this.commandQueue.Get().ExecuteCommandLists(1, &postCommandList);
        ThrowIfFailed(this.swapChain.Get().Present(1, 0));
        this.SignalFrame(frameIndex);
        return true;
    }

    public void Draw(SKBitmap bitmap, int framebufferWidth, int framebufferHeight)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        framebufferWidth = Math.Max(1, framebufferWidth);
        framebufferHeight = Math.Max(1, framebufferHeight);
        this.EnsureSwapChainSize((uint)framebufferWidth, (uint)framebufferHeight);
        this.EnsureUploadBuffers((uint)Math.Max(1, bitmap.Width), (uint)Math.Max(1, bitmap.Height));

        var frameIndex = (int)this.swapChain.Get().GetCurrentBackBufferIndex();
        this.WaitForFrame(frameIndex);
        this.damage[frameIndex].Update(bitmap);
        var bands = this.damage[frameIndex].Bands;
        this.CopyBitmap(bitmap, frameIndex, bands);

        ThrowIfFailed(this.commandAllocators[frameIndex].Get().Reset());
        ThrowIfFailed(this.commandLists[frameIndex].Get().Reset(this.commandAllocators[frameIndex], default(ComPtr<ID3D12PipelineState>)));

        var backBuffer = this.swapChain.Get().GetBuffer<ID3D12Resource>(this.swapChain.Get().GetCurrentBackBufferIndex());
        try
        {
            var backBufferPointer = *backBuffer.GetAddressOf();
            var before = CreateBarrier(backBufferPointer, ResourceStates.Present, ResourceStates.CopyDest);
            var after = CreateBarrier(backBufferPointer, ResourceStates.CopyDest, ResourceStates.Present);
            this.commandLists[frameIndex].Get().ResourceBarrier(1, &before);

            TextureCopyLocation destination = default;
            destination.PResource = backBufferPointer;
            destination.Type = TextureCopyType.SubresourceIndex;
            destination.Anonymous.SubresourceIndex = 0;

            TextureCopyLocation source = default;
            source.PResource = *this.uploadBuffers[frameIndex].GetAddressOf();
            source.Type = TextureCopyType.PlacedFootprint;
            source.Anonymous.PlacedFootprint = this.footprints[frameIndex];
            foreach (var (top, bottom) in bands)
            {
                var box = new Silk.NET.Direct3D12.Box { Top = (uint)top, Bottom = (uint)bottom, Right = (uint)bitmap.Width, Back = 1 };
                this.commandLists[frameIndex].Get().CopyTextureRegion(&destination, 0, (uint)top, 0, &source, &box);
            }
            this.commandLists[frameIndex].Get().ResourceBarrier(1, &after);
            ThrowIfFailed(this.commandLists[frameIndex].Get().Close());

            var commandList = (ID3D12CommandList*)*this.commandLists[frameIndex].GetAddressOf();
            this.commandQueue.Get().ExecuteCommandLists(1, &commandList);
            ThrowIfFailed(this.swapChain.Get().Present(1, 0));
            this.SignalFrame(frameIndex);
        }
        finally
        {
            backBuffer.Dispose();
        }
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        try
        {
            this.WaitForGpuIdle(ShutdownFenceMilliseconds);
        }
        catch
        {
        }

        this.ReleaseGpuSurfaces();
        this.grContext?.Dispose();
        this.grContext = null;

        for (var index = 0; index < FrameCount; index++)
        {
            if (this.mappedUploads[index] is not null)
            {
                this.uploadBuffers[index].Get().Unmap(0, (Silk.NET.Direct3D12.Range*)null);
                this.mappedUploads[index] = null;
            }

            this.uploadBuffers[index].Dispose();
            this.preCommandLists[index].Dispose();
            this.preCommandAllocators[index].Dispose();
            this.commandLists[index].Dispose();
            this.commandAllocators[index].Dispose();
        }

        if (this.fenceEvent != 0)
        {
            _ = CloseHandle(this.fenceEvent);
            this.fenceEvent = 0;
        }

        this.fence.Dispose();
        this.swapChain.Dispose();
        this.swapChain1.Dispose();
        this.composition?.Dispose();
        this.factory.Dispose();
        this.commandQueue.Dispose();
        this.device.Dispose();
        this.adapter.Dispose();
        this.dxgi.Dispose();
        this.d3d12.Dispose();
    }

    private void Initialize(nint windowHandle)
    {
        void* factoryPointer = null;
        var factoryId = SilkMarshal.GuidOf<IDXGIFactory2>();
        ThrowIfFailed(this.dxgi.CreateDXGIFactory2(0, ref factoryId, ref factoryPointer));
        this.factory = new ComPtr<IDXGIFactory2>((IDXGIFactory2*)factoryPointer);

        this.adapter = this.SelectAdapter();
        void* devicePointer = null;
        var deviceId = SilkMarshal.GuidOf<ID3D12Device>();
        var adapterUnknown = this.adapter.Handle is not null ? (IUnknown*)this.adapter.Handle : (IUnknown*)null;
        ThrowIfFailed(this.d3d12.CreateDevice(adapterUnknown, D3DFeatureLevel.Level110, ref deviceId, ref devicePointer));
        this.device = new ComPtr<ID3D12Device>((ID3D12Device*)devicePointer);

        CommandQueueDesc queueDescription = default;
        queueDescription.Type = CommandListType.Direct;
        ThrowIfFailed(this.device.Get().CreateCommandQueue(ref queueDescription, out this.commandQueue));
        this.TryInitializeSkiaGpu();
        this.composition = new WindowsDirectComposition(windowHandle);
        var swapChainDescription = new SwapChainDesc1
        {
            Width = this.framebufferWidth,
            Height = this.framebufferHeight,
            Format = Silk.NET.DXGI.Format.FormatB8G8R8A8Unorm,
            SampleDesc = new Silk.NET.DXGI.SampleDesc { Count = 1, Quality = 0 },
            BufferUsage = 0x20,
            BufferCount = FrameCount,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = AlphaMode.Premultiplied,
            Flags = 0
        };
        ThrowIfFailed(this.factory.Get().CreateSwapChainForComposition(
            this.commandQueue,
            ref swapChainDescription,
            default(ComPtr<IDXGIOutput>),
            ref this.swapChain1), "creating the swap chain");

        void* swapChainPointer = null;
        var swapChainId = SilkMarshal.GuidOf<IDXGISwapChain3>();
        ThrowIfFailed(this.swapChain1.Get().QueryInterface(ref swapChainId, ref swapChainPointer));
        this.swapChain = new ComPtr<IDXGISwapChain3>((IDXGISwapChain3*)swapChainPointer);
        this.composition.Attach((nint)this.swapChain1.Handle);

        for (var index = 0; index < FrameCount; index++)
        {
            ThrowIfFailed(this.device.Get().CreateCommandAllocator(CommandListType.Direct, out this.preCommandAllocators[index]));
            void* preCommandListPointer = null;
            var preCommandListId = SilkMarshal.GuidOf<ID3D12GraphicsCommandList>();
            ThrowIfFailed(this.device.Get().CreateCommandList(
                0,
                CommandListType.Direct,
                *this.preCommandAllocators[index].GetAddressOf(),
                (ID3D12PipelineState*)null,
                ref preCommandListId,
                ref preCommandListPointer));
            this.preCommandLists[index] = new ComPtr<ID3D12GraphicsCommandList>((ID3D12GraphicsCommandList*)preCommandListPointer);
            ThrowIfFailed(this.preCommandLists[index].Get().Close());

            ThrowIfFailed(this.device.Get().CreateCommandAllocator(CommandListType.Direct, out this.commandAllocators[index]));
            void* commandListPointer = null;
            var commandListId = SilkMarshal.GuidOf<ID3D12GraphicsCommandList>();
            ThrowIfFailed(this.device.Get().CreateCommandList(
                0,
                CommandListType.Direct,
                *this.commandAllocators[index].GetAddressOf(),
                (ID3D12PipelineState*)null,
                ref commandListId,
                ref commandListPointer));
            this.commandLists[index] = new ComPtr<ID3D12GraphicsCommandList>((ID3D12GraphicsCommandList*)commandListPointer);
            ThrowIfFailed(this.commandLists[index].Get().Close());
        }

        ThrowIfFailed(this.device.Get().CreateFence(0, FenceFlags.None, out this.fence));
        this.fenceEvent = CreateEventW(0, false, false, null);
        if (this.fenceEvent == 0)
        {
            throw new InvalidOperationException("Could not create the Direct3D 12 fence event.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        }
    }

    private void EnsureSwapChainSize(uint width, uint height)
    {
        if (width == this.framebufferWidth && height == this.framebufferHeight)
        {
            return;
        }

        this.WaitForGpuIdle();
        this.ReleaseGpuSurfaces();
        ThrowIfFailed(this.swapChain.Get().ResizeBuffers(
            FrameCount,
            width,
            height,
            Silk.NET.DXGI.Format.FormatB8G8R8A8Unorm,
            0));
        this.framebufferWidth = width;
        this.framebufferHeight = height;
        foreach (var tracker in this.damage) tracker.Reset();
    }

    private ComPtr<IDXGIAdapter1> SelectAdapter()
    {
        for (uint index = 0; ; index++)
        {
            IDXGIAdapter1* candidate = null;
            var hr = this.factory.Get().EnumAdapters1(index, &candidate);
            if (hr < 0 || candidate is null) break;
            AdapterDesc1 desc = default;
            candidate->GetDesc1(&desc);
            if ((desc.Flags & (uint)AdapterFlag.Software) == 0)
            {
                return new ComPtr<IDXGIAdapter1>(candidate);
            }
            candidate->Release();
        }
        IDXGIAdapter1* first = null;
        if (this.factory.Get().EnumAdapters1(0, &first) >= 0 && first is not null)
        {
            return new ComPtr<IDXGIAdapter1>(first);
        }
        return default;
    }

    private void TryInitializeSkiaGpu()
    {
        if (this.adapter.Handle is null) return;
        try
        {
            var backend = new GRD3DBackendContext
            {
                Adapter = (nint)this.adapter.Handle,
                Device = (nint)this.device.Handle,
                Queue = (nint)this.commandQueue.Handle,
            };
            this.grContext = GRContext.CreateDirect3D(backend);
        }
        catch
        {
            this.grContext?.Dispose();
            this.grContext = null;
        }
    }

    private void EnsureGpuSurfaces()
    {
        if (this.grContext is null || this.gpuSurfaces[0] is not null) return;
        try
        {
            for (var index = 0; index < FrameCount; index++)
            {
                this.gpuBackBuffers[index] = this.swapChain.Get().GetBuffer<ID3D12Resource>((uint)index);
                var info = new GRD3DTextureResourceInfo
                {
                    Resource = (nint)(*this.gpuBackBuffers[index].GetAddressOf()),
                    ResourceState = (uint)ResourceStates.RenderTarget,
                    Format = (uint)Silk.NET.DXGI.Format.FormatB8G8R8A8Unorm,
                    SampleCount = 1,
                    LevelCount = 1,
                };
                var target = new GRBackendRenderTarget((int)this.framebufferWidth, (int)this.framebufferHeight, info);
                var surface = SKSurface.Create(this.grContext, target, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888);
                if (surface is null)
                {
                    target.Dispose();
                    throw new InvalidOperationException("Could not create Skia D3D12 render target surface.");
                }
                this.gpuRenderTargets[index] = target;
                this.gpuSurfaces[index] = surface;
            }
        }
        catch
        {
            this.ReleaseGpuSurfaces();
            this.grContext?.Dispose();
            this.grContext = null;
        }
    }

    private void ReleaseGpuSurfaces()
    {
        this.grContext?.Flush(submit: true, synchronous: true);
        for (var index = 0; index < FrameCount; index++)
        {
            this.gpuSurfaces[index]?.Dispose();
            this.gpuSurfaces[index] = null;
            this.gpuRenderTargets[index]?.Dispose();
            this.gpuRenderTargets[index] = null;
            this.gpuBackBuffers[index].Dispose();
            this.gpuBackBuffers[index] = default;
        }
    }

    private void EnsureUploadBuffers(uint width, uint height)
    {
        if (width == this.uploadWidth && height == this.uploadHeight)
        {
            return;
        }

        this.WaitForGpuIdle();
        var textureDescription = new ResourceDesc
        {
            Dimension = ResourceDimension.Texture2D,
            Alignment = 0,
            Width = width,
            Height = height,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = Silk.NET.DXGI.Format.FormatB8G8R8A8Unorm,
            SampleDesc = new Silk.NET.DXGI.SampleDesc { Count = 1, Quality = 0 },
            Layout = TextureLayout.LayoutUnknown,
            Flags = ResourceFlags.None
        };
        uint rowCount = 0;
        ulong rowSize = 0;
        ulong totalSize = 0;
        this.device.Get().GetCopyableFootprints(ref textureDescription, 0, 1, 0, ref this.footprints[0], ref rowCount, ref rowSize, ref totalSize);
        for (var index = 1; index < FrameCount; index++)
        {
            this.footprints[index] = this.footprints[0];
        }

        var bufferDescription = new ResourceDesc
        {
            Dimension = ResourceDimension.Buffer,
            Alignment = 0,
            Width = totalSize,
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = Silk.NET.DXGI.Format.FormatUnknown,
            SampleDesc = new Silk.NET.DXGI.SampleDesc { Count = 1, Quality = 0 },
            Layout = TextureLayout.LayoutRowMajor,
            Flags = ResourceFlags.None
        };
        var uploadHeap = new HeapProperties { Type = HeapType.Upload };
        for (var index = 0; index < FrameCount; index++)
        {
            if (this.mappedUploads[index] is not null)
            {
                this.uploadBuffers[index].Get().Unmap(0, (Silk.NET.Direct3D12.Range*)null);
                this.mappedUploads[index] = null;
            }

            this.uploadBuffers[index].Dispose();
            ThrowIfFailed(this.device.Get().CreateCommittedResource(
                &uploadHeap,
                HeapFlags.None,
                &bufferDescription,
                ResourceStates.GenericRead,
                (ClearValue*)null,
                out this.uploadBuffers[index]));
            ThrowIfFailed(this.uploadBuffers[index].Get().Map(0, (Silk.NET.Direct3D12.Range*)null, ref this.mappedUploads[index]));
        }

        this.uploadWidth = width;
        this.uploadHeight = height;
    }

    private void CopyBitmap(SKBitmap bitmap, int frameIndex, IReadOnlyList<(int Top, int Bottom)> bands)
    {
        var pixels = bitmap.GetPixelSpan();
        var rowPitch = checked((int)this.footprints[frameIndex].Footprint.RowPitch);
        var rowBytes = Math.Min(bitmap.RowBytes, pixels.Length / bitmap.Height);
        foreach (var (top, bottom) in bands)
        {
            for (var y = top; y < bottom; y++)
            {
                var source = pixels.Slice(y * bitmap.RowBytes, rowBytes);
                var destination = new Span<byte>((byte*)this.mappedUploads[frameIndex] + y * rowPitch, rowBytes);
                CopyBitmapRow(source, destination, bitmap.ColorType);
            }
        }
    }

    internal static void CopyBitmapRow(ReadOnlySpan<byte> source, Span<byte> destination, SKColorType color)
    {
        if (color != SKColorType.Rgba8888) { source.CopyTo(destination); return; }
        var pixels = source.Length / 4 * 4;
        for (var index = 0; index < pixels; index += 4)
        {
            destination[index] = source[index + 2];
            destination[index + 1] = source[index + 1];
            destination[index + 2] = source[index];
            destination[index + 3] = source[index + 3];
        }
        source[pixels..].CopyTo(destination[pixels..]);
    }

    private void SignalFrame(int frameIndex)
    {
        this.fenceValue++;
        this.fenceValues[frameIndex] = this.fenceValue;
        ThrowIfFailed(this.commandQueue.Get().Signal(this.fence, this.fenceValue));
    }

    private void WaitForFrame(int frameIndex)
    {
        var value = this.fenceValues[frameIndex];
        if (value == 0 || this.fence.Get().GetCompletedValue() >= value)
        {
            return;
        }

        this.WaitForFence(value);
    }

    private void WaitForGpuIdle(uint milliseconds = Infinite)
    {
        if (this.commandQueue.Handle is null)
        {
            return;
        }

        this.fenceValue++;
        ThrowIfFailed(this.commandQueue.Get().Signal(this.fence, this.fenceValue));
        this.WaitForFence(this.fenceValue, milliseconds);
    }

    private void WaitForFence(ulong value, uint milliseconds = Infinite)
    {
        ThrowIfFailed(this.fence.Get().SetEventOnCompletion(value, (void*)this.fenceEvent));
        var wait = WaitForSingleObject(this.fenceEvent, milliseconds);
        if (wait == 0xffffffff)
        {
            throw new InvalidOperationException("Waiting for the Direct3D 12 fence failed.", Marshal.GetExceptionForHR(Marshal.GetHRForLastWin32Error()));
        }
    }

    private static ResourceBarrier CreateBarrier(ID3D12Resource* resource, ResourceStates before, ResourceStates after)
    {
        return new ResourceBarrier
        {
            Type = ResourceBarrierType.Transition,
            Flags = ResourceBarrierFlags.None,
            Anonymous = new ResourceBarrierUnion
            {
                Transition = new ResourceTransitionBarrier
                {
                    PResource = resource,
                    Subresource = 0xffffffff,
                    StateBefore = before,
                    StateAfter = after
                }
            }
        };
    }

    private static void ThrowIfFailed(int result, string? operation = null)
    {
        if (result < 0)
        {
            var context = operation is null ? "" : $" while {operation}";
            throw new InvalidOperationException($"Direct3D 12 call failed{context}: 0x{(uint)result:x8}", Marshal.GetExceptionForHR(result));
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateEventW(nint securityAttributes, [MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)] bool manualReset, [MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)] bool initialState, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
}
