namespace Kaze.Rendering;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Silk.NET.Core.Native;
using Silk.NET.WebGPU;
using Silk.NET.Windowing;
using SkiaSharp;

public sealed unsafe class WgpuSurfaceRenderer : ISurfaceRenderer
{
    private const string Shader = """
        struct VertexOutput {
            @builtin(position) position: vec4f,
            @location(0) uv: vec2f,
        }

        @vertex
        fn vertex_main(@builtin(vertex_index) index: u32) -> VertexOutput {
            var positions = array<vec2f, 3>(
                vec2f(-1.0, -1.0),
                vec2f(3.0, -1.0),
                vec2f(-1.0, 3.0),
            );
            var output: VertexOutput;
            output.position = vec4f(positions[index], 0.0, 1.0);
            output.uv = positions[index] * vec2f(0.5, -0.5) + vec2f(0.5, 0.5);
            return output;
        }

        @group(0) @binding(0) var frame_texture: texture_2d<f32>;
        @group(0) @binding(1) var frame_sampler: sampler;

        fn srgb_to_linear(rgb: vec3f) -> vec3f {
            let lower = rgb / 12.92;
            let upper = pow((rgb + vec3f(0.055)) / 1.055, vec3f(2.4));
            return select(upper, lower, rgb <= vec3f(0.04045));
        }

        @fragment
        fn fragment_main(input: VertexOutput) -> @location(0) vec4f {
            let color = textureSample(frame_texture, frame_sampler, input.uv);
            return COLOR_OUTPUT;
        }
        """;

    private readonly WebGPU webGpu = null!;
    private readonly Instance* instance;
    private readonly Surface* surface;
    private readonly Adapter* adapter;
    private readonly Device* device;
    private readonly Queue* queue;
    private readonly TextureFormat surfaceFormat;
    private readonly CompositeAlphaMode alphaMode;
    private readonly MetalDirectRenderer? metalDirect;
    private readonly VulkanDirectRenderer? vulkanDirect;
    private ShaderModule* shaderModule;
    private BindGroupLayout* bindGroupLayout;
    private PipelineLayout* pipelineLayout;
    private RenderPipeline* pipeline;
    private Sampler* sampler;
    private Texture* frameTexture;
    private TextureView* frameTextureView;
    private BindGroup* frameBindGroup;
    private byte[] uploadPixels = [];
    private readonly SurfaceDamage damage = new();
    private uint surfaceWidth;
    private uint surfaceHeight;
    private uint frameWidth;
    private uint frameHeight;
    private bool disposed;

    public WgpuSurfaceRenderer(IWindow window)
    {
        if (OperatingSystem.IsMacOS() && window.Native?.Cocoa is { } cocoa)
        {
            var layer = CreateMetalLayer(cocoa);
            this.metalDirect = MetalDirectRenderer.TryCreate(layer);
            if (this.metalDirect is not null)
            {
                this.alphaMode = CompositeAlphaMode.Premultiplied;
                return;
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            this.vulkanDirect = VulkanDirectRenderer.TryCreate(window, window.FramebufferSize.X, window.FramebufferSize.Y);
            if (this.vulkanDirect is not null)
            {
                this.alphaMode = this.vulkanDirect.SupportsTransparency ? CompositeAlphaMode.Premultiplied : CompositeAlphaMode.Opaque;
                return;
            }
        }

        this.webGpu = WebGPU.GetApi();
        InstanceDescriptor instanceDescriptor = default;
        this.instance = this.webGpu.CreateInstance(in instanceDescriptor);
        if (this.instance is null)
        {
            throw new InvalidOperationException("Could not create the wgpu instance.");
        }

        try
        {
            this.surface = this.CreateSurface(window);
            this.adapter = this.RequestAdapter();
            this.device = this.RequestDevice();
            this.queue = this.webGpu.DeviceGetQueue(this.device);
            this.surfaceFormat = this.SelectSurfaceFormat();
            this.alphaMode = this.SelectAlphaMode();
            this.ConfigureSurface((uint)Math.Max(1, window.FramebufferSize.X), (uint)Math.Max(1, window.FramebufferSize.Y));
        }
        catch
        {
            this.Dispose();
            throw;
        }
    }

    internal static string ShaderFor(TextureFormat format)
        => Shader.Replace("COLOR_OUTPUT", WgpuSurfaceColor.IsSrgb(format) ? "vec4f(select(vec3f(0.0), srgb_to_linear(color.rgb / color.a) * color.a, color.a > 0.0), color.a)" : "color");

    public bool SupportsTransparency => this.alphaMode != CompositeAlphaMode.Opaque;
    public bool SupportsDirectCanvas => this.metalDirect?.IsAvailable == true || this.vulkanDirect?.IsAvailable == true;

    public bool Draw(int framebufferWidth, int framebufferHeight, Action<SKCanvas> draw)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        if (this.metalDirect is { IsAvailable: true } metal)
        {
            return metal.Draw(framebufferWidth, framebufferHeight, draw);
        }
        if (this.vulkanDirect is { IsAvailable: true } vulkan)
        {
            return vulkan.Draw(framebufferWidth, framebufferHeight, draw);
        }
        return false;
    }

    public void Draw(SKBitmap bitmap, int framebufferWidth, int framebufferHeight)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);
        if (this.SupportsDirectCanvas)
        {
            if (this.Draw(framebufferWidth, framebufferHeight, canvas =>
            {
                var rect = new SKRect(0, 0, bitmap.Width, bitmap.Height);
                canvas.DrawBitmap(bitmap, rect, rect, new SKSamplingOptions(SKFilterMode.Nearest));
            })) return;
        }
        if (this.webGpu is null) return;
        var width = (uint)Math.Max(1, framebufferWidth);
        var height = (uint)Math.Max(1, framebufferHeight);
        this.ConfigureSurface(width, height);
        // Windows can replace an opaque wgpu surface before it draws a frame.
        if (this.pipeline is null)
        {
            try { this.CreatePipeline(); }
            catch
            {
                this.Dispose();
                throw;
            }
        }
        this.EnsureFrameTexture((uint)Math.Max(1, bitmap.Width), (uint)Math.Max(1, bitmap.Height));
        this.damage.Update(bitmap);
        this.UploadBitmap(bitmap);

        SurfaceTexture surfaceTexture = default;
        this.webGpu.SurfaceGetCurrentTexture(this.surface, ref surfaceTexture);
        if (surfaceTexture.Status is SurfaceGetCurrentTextureStatus.Outdated
            or SurfaceGetCurrentTextureStatus.Lost
            or SurfaceGetCurrentTextureStatus.Timeout)
        {
            this.ConfigureSurface(width, height, true);
            surfaceTexture = default;
            this.webGpu.SurfaceGetCurrentTexture(this.surface, ref surfaceTexture);
        }

        if (surfaceTexture.Status != SurfaceGetCurrentTextureStatus.Success)
        {
            throw new InvalidOperationException($"wgpu could not acquire the surface texture: {surfaceTexture.Status}.");
        }

        TextureView* targetView = null;
        RenderPassEncoder* renderPass = null;
        CommandEncoder* encoder = null;
        CommandBuffer* commandBuffer = null;
        try
        {
            targetView = this.webGpu.TextureCreateView(surfaceTexture.Texture, (TextureViewDescriptor*)null);
            CommandEncoderDescriptor commandEncoderDescriptor = default;
            encoder = this.webGpu.DeviceCreateCommandEncoder(this.device, ref commandEncoderDescriptor);
            var colorAttachment = new RenderPassColorAttachment
            {
                View = targetView,
                LoadOp = LoadOp.Clear,
                StoreOp = StoreOp.Store,
                ClearValue = new Color()
            };
            var renderPassDescriptor = new RenderPassDescriptor
            {
                ColorAttachmentCount = 1,
                ColorAttachments = &colorAttachment
            };
            renderPass = this.webGpu.CommandEncoderBeginRenderPass(encoder, ref renderPassDescriptor);
            this.webGpu.RenderPassEncoderSetPipeline(renderPass, this.pipeline);
            this.webGpu.RenderPassEncoderSetBindGroup(renderPass, 0, this.frameBindGroup, 0, (uint*)null);
            this.webGpu.RenderPassEncoderDraw(renderPass, 3, 1, 0, 0);
            this.webGpu.RenderPassEncoderEnd(renderPass);
            renderPass = null;

            CommandBufferDescriptor finishDescriptor = default;
            commandBuffer = this.webGpu.CommandEncoderFinish(encoder, ref finishDescriptor);
            this.webGpu.QueueSubmit(this.queue, 1, ref commandBuffer);
            this.webGpu.SurfacePresent(this.surface);
        }
        finally
        {
            if (renderPass is not null)
            {
                this.webGpu.RenderPassEncoderRelease(renderPass);
            }

            if (commandBuffer is not null)
            {
                this.webGpu.CommandBufferRelease(commandBuffer);
            }

            if (encoder is not null)
            {
                this.webGpu.CommandEncoderRelease(encoder);
            }

            if (targetView is not null)
            {
                this.webGpu.TextureViewRelease(targetView);
            }

            if (surfaceTexture.Texture is not null)
            {
                this.webGpu.TextureRelease(surfaceTexture.Texture);
            }
        }
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        this.metalDirect?.Dispose();
        this.vulkanDirect?.Dispose();
        if (this.webGpu is null)
        {
            return;
        }
        if (this.frameBindGroup is not null)
        {
            this.webGpu.BindGroupRelease(this.frameBindGroup);
            this.frameBindGroup = null;
        }

        if (this.frameTextureView is not null)
        {
            this.webGpu.TextureViewRelease(this.frameTextureView);
            this.frameTextureView = null;
        }

        if (this.frameTexture is not null)
        {
            this.webGpu.TextureDestroy(this.frameTexture);
            this.webGpu.TextureRelease(this.frameTexture);
            this.frameTexture = null;
        }

        if (this.sampler is not null)
        {
            this.webGpu.SamplerRelease(this.sampler);
            this.sampler = null;
        }

        if (this.pipeline is not null)
        {
            this.webGpu.RenderPipelineRelease(this.pipeline);
            this.pipeline = null;
        }

        if (this.pipelineLayout is not null)
        {
            this.webGpu.PipelineLayoutRelease(this.pipelineLayout);
            this.pipelineLayout = null;
        }

        if (this.bindGroupLayout is not null)
        {
            this.webGpu.BindGroupLayoutRelease(this.bindGroupLayout);
            this.bindGroupLayout = null;
        }

        if (this.shaderModule is not null)
        {
            this.webGpu.ShaderModuleRelease(this.shaderModule);
            this.shaderModule = null;
        }

        if (this.queue is not null)
        {
            this.webGpu.QueueRelease(this.queue);
        }

        if (this.device is not null)
        {
            this.webGpu.DeviceRelease(this.device);
        }

        if (this.adapter is not null)
        {
            this.webGpu.AdapterRelease(this.adapter);
        }

        if (this.surface is not null)
        {
            this.webGpu.SurfaceRelease(this.surface);
        }

        if (this.instance is not null)
        {
            this.webGpu.InstanceRelease(this.instance);
        }

        this.webGpu.Dispose();
    }

    private Surface* CreateSurface(IWindow window)
    {
        var native = window.Native ?? throw new InvalidOperationException("The window did not expose a native handle for wgpu.");
        SurfaceDescriptor descriptor = default;
        if (native.Win32 is { } win32)
        {
            var source = new SurfaceDescriptorFromWindowsHWND
            {
                Chain = new ChainedStruct { SType = SType.SurfaceDescriptorFromWindowsHwnd },
                Hinstance = (void*)win32.HInstance,
                Hwnd = (void*)win32.Hwnd
            };
            descriptor.NextInChain = &source.Chain;
            return this.webGpu.InstanceCreateSurface(this.instance, ref descriptor);
        }

        if (native.X11 is { } x11)
        {
            var source = new SurfaceDescriptorFromXlibWindow
            {
                Chain = new ChainedStruct { SType = SType.SurfaceDescriptorFromXlibWindow },
                Display = (void*)x11.Display,
                Window = (ulong)x11.Window
            };
            descriptor.NextInChain = &source.Chain;
            return this.webGpu.InstanceCreateSurface(this.instance, ref descriptor);
        }

        if (native.Wayland is { } wayland)
        {
            var source = new SurfaceDescriptorFromWaylandSurface
            {
                Chain = new ChainedStruct { SType = SType.SurfaceDescriptorFromWaylandSurface },
                Display = (void*)wayland.Display,
                Surface = (void*)wayland.Surface
            };
            descriptor.NextInChain = &source.Chain;
            return this.webGpu.InstanceCreateSurface(this.instance, ref descriptor);
        }

        if (native.Cocoa is { } cocoa)
        {
            var layer = CreateMetalLayer(cocoa);
            var source = new SurfaceDescriptorFromMetalLayer
            {
                Chain = new ChainedStruct { SType = SType.SurfaceDescriptorFromMetalLayer },
                Layer = (void*)layer
            };
            descriptor.NextInChain = &source.Chain;
            return this.webGpu.InstanceCreateSurface(this.instance, ref descriptor);
        }

        throw new PlatformNotSupportedException($"wgpu cannot create a surface for the native window kind {native.Kind}.");
    }

    private Adapter* RequestAdapter()
    {
        var state = stackalloc AdapterRequest[1];
        var options = new RequestAdapterOptions { CompatibleSurface = this.surface };
        this.webGpu.InstanceRequestAdapter(this.instance, &options, new PfnRequestAdapterCallback(&OnAdapterRequested), state);
        this.WaitForRequest(this.instance, ref state->Completed, "adapter");
        if (state->Status != RequestAdapterStatus.Success || state->Adapter is null)
        {
            throw new InvalidOperationException($"wgpu could not request an adapter: {state->Status}.");
        }

        return state->Adapter;
    }

    private Device* RequestDevice()
    {
        var state = stackalloc DeviceRequest[1];
        DeviceDescriptor descriptor = default;
        this.webGpu.AdapterRequestDevice(this.adapter, &descriptor, new PfnRequestDeviceCallback(&OnDeviceRequested), state);
        this.WaitForRequest(this.instance, ref state->Completed, "device");
        if (state->Status != RequestDeviceStatus.Success || state->Device is null)
        {
            throw new InvalidOperationException($"wgpu could not request a device: {state->Status}.");
        }

        return state->Device;
    }

    private TextureFormat SelectSurfaceFormat()
    {
        var preferred = this.webGpu.SurfaceGetPreferredFormat(this.surface, this.adapter);
        if (!WgpuSurfaceColor.IsSrgb(preferred))
        {
            return preferred;
        }

        SurfaceCapabilities capabilities = default;
        this.webGpu.SurfaceGetCapabilities(this.surface, this.adapter, ref capabilities);
        try
        {
            var formats = new ReadOnlySpan<TextureFormat>(capabilities.Formats, checked((int)capabilities.FormatCount));
            return WgpuSurfaceColor.SelectFormat(preferred, formats);
        }
        finally
        {
            this.webGpu.SurfaceCapabilitiesFreeMembers(capabilities);
        }
    }

    private CompositeAlphaMode SelectAlphaMode()
    {
        SurfaceCapabilities capabilities = default;
        this.webGpu.SurfaceGetCapabilities(this.surface, this.adapter, ref capabilities);
        try
        {
            var modes = new ReadOnlySpan<CompositeAlphaMode>(capabilities.AlphaModes, checked((int)capabilities.AlphaModeCount));
            return SelectAlphaMode(modes);
        }
        finally { this.webGpu.SurfaceCapabilitiesFreeMembers(capabilities); }
    }

    internal static CompositeAlphaMode SelectAlphaMode(ReadOnlySpan<CompositeAlphaMode> modes)
        => modes.Contains(CompositeAlphaMode.Premultiplied) ? CompositeAlphaMode.Premultiplied : CompositeAlphaMode.Opaque;

    private void CreatePipeline()
    {
        var shaderBytes = Encoding.UTF8.GetBytes(ShaderFor(this.surfaceFormat) + '\0');
        fixed (byte* code = shaderBytes)
        {
            var wgsl = new ShaderModuleWGSLDescriptor
            {
                Chain = new ChainedStruct { SType = SType.ShaderModuleWgslDescriptor },
                Code = code
            };
            var shaderDescriptor = new ShaderModuleDescriptor { NextInChain = &wgsl.Chain };
            this.shaderModule = this.webGpu.DeviceCreateShaderModule(this.device, ref shaderDescriptor);
        }

        var bindingEntries = stackalloc BindGroupLayoutEntry[2];
        bindingEntries[0] = new BindGroupLayoutEntry
        {
            Binding = 0,
            Visibility = ShaderStage.Fragment,
            Texture = new TextureBindingLayout
            {
                SampleType = TextureSampleType.Float,
                ViewDimension = TextureViewDimension.Dimension2D
            }
        };
        bindingEntries[1] = new BindGroupLayoutEntry
        {
            Binding = 1,
            Visibility = ShaderStage.Fragment,
            Sampler = new SamplerBindingLayout { Type = SamplerBindingType.Filtering }
        };
        var bindingLayoutDescriptor = new BindGroupLayoutDescriptor
        {
            EntryCount = 2,
            Entries = bindingEntries
        };
        this.bindGroupLayout = this.webGpu.DeviceCreateBindGroupLayout(this.device, ref bindingLayoutDescriptor);

        var layouts = stackalloc BindGroupLayout*[1];
        layouts[0] = this.bindGroupLayout;
        var pipelineLayoutDescriptor = new PipelineLayoutDescriptor
        {
            BindGroupLayoutCount = 1,
            BindGroupLayouts = layouts
        };
        this.pipelineLayout = this.webGpu.DeviceCreatePipelineLayout(this.device, ref pipelineLayoutDescriptor);

        var samplerDescriptor = new SamplerDescriptor
        {
            AddressModeU = AddressMode.ClampToEdge,
            AddressModeV = AddressMode.ClampToEdge,
            AddressModeW = AddressMode.ClampToEdge,
            MagFilter = FilterMode.Linear,
            MinFilter = FilterMode.Linear,
            MipmapFilter = MipmapFilterMode.Nearest,
            LodMaxClamp = 32,
            MaxAnisotropy = 1
        };
        this.sampler = this.webGpu.DeviceCreateSampler(this.device, ref samplerDescriptor);

        var vertexEntry = SilkMarshal.StringToPtr("vertex_main");
        var fragmentEntry = SilkMarshal.StringToPtr("fragment_main");
        try
        {
            var target = new ColorTargetState
            {
                Format = this.surfaceFormat,
                WriteMask = ColorWriteMask.All
            };
            var fragment = new FragmentState
            {
                Module = this.shaderModule,
                EntryPoint = (byte*)fragmentEntry,
                TargetCount = 1,
                Targets = &target
            };
            var pipelineDescriptor = new RenderPipelineDescriptor
            {
                Layout = this.pipelineLayout,
                Vertex = new VertexState
                {
                    Module = this.shaderModule,
                    EntryPoint = (byte*)vertexEntry
                },
                Primitive = new PrimitiveState
                {
                    Topology = PrimitiveTopology.TriangleList,
                    FrontFace = FrontFace.Ccw,
                    CullMode = CullMode.None
                },
                Multisample = new MultisampleState { Count = 1, Mask = uint.MaxValue },
                Fragment = &fragment
            };
            this.pipeline = this.webGpu.DeviceCreateRenderPipeline(this.device, ref pipelineDescriptor);
        }
        finally
        {
            SilkMarshal.Free(vertexEntry);
            SilkMarshal.Free(fragmentEntry);
        }

        if (this.pipeline is null || this.sampler is null)
        {
            throw new InvalidOperationException("Could not create the wgpu presentation pipeline.");
        }
    }

    private void ConfigureSurface(uint width, uint height, bool force = false)
    {
        if (!force && width == this.surfaceWidth && height == this.surfaceHeight)
        {
            return;
        }

        var configuration = new SurfaceConfiguration
        {
            Device = this.device,
            Format = this.surfaceFormat,
            Usage = TextureUsage.RenderAttachment,
            AlphaMode = this.alphaMode,
            Width = width,
            Height = height,
            PresentMode = PresentMode.Fifo
        };
        this.webGpu.SurfaceConfigure(this.surface, ref configuration);
        this.surfaceWidth = width;
        this.surfaceHeight = height;
    }

    private void EnsureFrameTexture(uint width, uint height)
    {
        if (width == this.frameWidth && height == this.frameHeight)
        {
            return;
        }

        if (this.frameBindGroup is not null)
        {
            this.webGpu.BindGroupRelease(this.frameBindGroup);
            this.frameBindGroup = null;
        }

        if (this.frameTextureView is not null)
        {
            this.webGpu.TextureViewRelease(this.frameTextureView);
            this.frameTextureView = null;
        }

        if (this.frameTexture is not null)
        {
            this.webGpu.TextureDestroy(this.frameTexture);
            this.webGpu.TextureRelease(this.frameTexture);
            this.frameTexture = null;
        }

        var textureDescriptor = new TextureDescriptor
        {
            Usage = TextureUsage.TextureBinding | TextureUsage.CopyDst,
            Dimension = TextureDimension.Dimension2D,
            Size = new Extent3D { Width = width, Height = height, DepthOrArrayLayers = 1 },
            Format = TextureFormat.Rgba8Unorm,
            MipLevelCount = 1,
            SampleCount = 1
        };
        this.frameTexture = this.webGpu.DeviceCreateTexture(this.device, ref textureDescriptor);
        this.frameTextureView = this.webGpu.TextureCreateView(this.frameTexture, (TextureViewDescriptor*)null);

        var entries = stackalloc BindGroupEntry[2];
        entries[0] = new BindGroupEntry { Binding = 0, TextureView = this.frameTextureView };
        entries[1] = new BindGroupEntry { Binding = 1, Sampler = this.sampler };
        var descriptor = new BindGroupDescriptor
        {
            Layout = this.bindGroupLayout,
            EntryCount = 2,
            Entries = entries
        };
        this.frameBindGroup = this.webGpu.DeviceCreateBindGroup(this.device, ref descriptor);
        this.frameWidth = width;
        this.frameHeight = height;
    }

    private void UploadBitmap(SKBitmap bitmap)
    {
        var pixels = bitmap.GetPixelSpan();
        var rowBytes = bitmap.RowBytes;
        var aligned = (rowBytes & 255) == 0;
        if (aligned)
        {
            fixed (byte* data = pixels)
            {
                foreach (var (top, bottom) in this.damage.Bands)
                {
                    var height = bottom - top;
                    var destination = new ImageCopyTexture { Texture = this.frameTexture, Aspect = TextureAspect.All, Origin = new Origin3D { Y = (uint)top } };
                    var layout = new TextureDataLayout { BytesPerRow = (uint)rowBytes, RowsPerImage = (uint)height };
                    var size = new Extent3D { Width = (uint)bitmap.Width, Height = (uint)height, DepthOrArrayLayers = 1 };
                    this.webGpu.QueueWriteTexture(this.queue, ref destination, data + top * rowBytes, (nuint)(rowBytes * height), ref layout, ref size);
                }
            }
            return;
        }

        var rowPitch = checked(((rowBytes + 255) / 256) * 256);
        var maxBandRows = 0;
        foreach (var (top, bottom) in this.damage.Bands) maxBandRows = Math.Max(maxBandRows, bottom - top);
        if (maxBandRows == 0) return;
        var requiredLength = checked(rowPitch * maxBandRows);
        if (this.uploadPixels.Length < requiredLength)
        {
            this.uploadPixels = new byte[requiredLength];
        }

        fixed (byte* data = this.uploadPixels)
        {
            foreach (var (top, bottom) in this.damage.Bands)
            {
                var height = bottom - top;
                for (var row = 0; row < height; row++)
                {
                    pixels.Slice((top + row) * rowBytes, rowBytes).CopyTo(this.uploadPixels.AsSpan(row * rowPitch, rowBytes));
                }
                var destination = new ImageCopyTexture { Texture = this.frameTexture, Aspect = TextureAspect.All, Origin = new Origin3D { Y = (uint)top } };
                var layout = new TextureDataLayout { BytesPerRow = (uint)rowPitch, RowsPerImage = (uint)height };
                var size = new Extent3D { Width = (uint)bitmap.Width, Height = (uint)height, DepthOrArrayLayers = 1 };
                this.webGpu.QueueWriteTexture(this.queue, ref destination, data, (nuint)(rowPitch * (height - 1) + rowBytes), ref layout, ref size);
            }
        }
    }

    private void WaitForRequest(Instance* instance, ref bool completed, string resource)
    {
        var started = Environment.TickCount64;
        while (!completed)
        {
            this.webGpu.InstanceProcessEvents(instance);
            if (Environment.TickCount64 - started > 10_000)
            {
                throw new TimeoutException($"wgpu timed out while requesting the {resource}.");
            }

            Thread.Yield();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnAdapterRequested(RequestAdapterStatus status, Adapter* adapter, byte* message, void* userdata)
    {
        var state = (AdapterRequest*)userdata;
        state->Status = status;
        state->Adapter = adapter;
        state->Completed = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnDeviceRequested(RequestDeviceStatus status, Device* device, byte* message, void* userdata)
    {
        var state = (DeviceRequest*)userdata;
        state->Status = status;
        state->Device = device;
        state->Completed = true;
    }

    private static nint CreateMetalLayer(nint nsWindow)
    {
        var className = Marshal.StringToHGlobalAnsi("CAMetalLayer");
        try
        {
            var layerClass = objc_getClass(className);
            if (layerClass == 0)
            {
                throw new PlatformNotSupportedException("The macOS CAMetalLayer class could not be loaded.");
            }

            var layer = objc_msgSend(layerClass, sel_registerName("layer"));
            var contentView = objc_msgSend(nsWindow, sel_registerName("contentView"));
            objc_msgSend_bool(layer, sel_registerName("setOpaque:"), 0);
            objc_msgSend_bool(contentView, sel_registerName("setWantsLayer:"), 1);
            objc_msgSend(contentView, sel_registerName("setLayer:"), layer);
            return layer;
        }
        finally
        {
            Marshal.FreeHGlobal(className);
        }
    }

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint objc_getClass(nint name);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern nint sel_registerName([MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPStr)] string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint objc_msgSend(nint receiver, nint selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend(nint receiver, nint selector, nint argument);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void objc_msgSend_bool(nint receiver, nint selector, byte value);

    private struct AdapterRequest
    {
        public RequestAdapterStatus Status;
        public Adapter* Adapter;
        public bool Completed;
    }

    private struct DeviceRequest
    {
        public RequestDeviceStatus Status;
        public Device* Device;
        public bool Completed;
    }
}
