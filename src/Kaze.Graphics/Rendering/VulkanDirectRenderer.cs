namespace Kaze.Rendering;

using System.Runtime.InteropServices;
using Silk.NET.Core.Contexts;
using Silk.NET.Core.Native;
using Silk.NET.Windowing;
using SkiaSharp;

/// <summary>
/// Linux Vulkan direct GPU presentation using Skia's GRContext.CreateVulkan on X11 or Wayland.
/// Falls back cleanly to wgpu if Vulkan or the required windowing surface extension is unavailable.
/// </summary>
internal sealed unsafe class VulkanDirectRenderer : IDisposable
{
    private const uint VkStructureTypeApplicationInfo = 0;
    private const uint VkStructureTypeInstanceCreateInfo = 1;
    private const uint VkStructureTypeDeviceQueueCreateInfo = 2;
    private const uint VkStructureTypeDeviceCreateInfo = 3;
    private const uint VkStructureTypeSubmitInfo = 4;
    private const uint VkStructureTypeFenceCreateInfo = 8;
    private const uint VkStructureTypeSemaphoreCreateInfo = 9;
    private const uint VkStructureTypeCommandPoolCreateInfo = 39;
    private const uint VkStructureTypeCommandBufferAllocateInfo = 40;
    private const uint VkStructureTypeCommandBufferBeginInfo = 42;
    private const uint VkStructureTypeImageMemoryBarrier = 45;
    private const uint VkStructureTypeSwapchainCreateInfoKhr = 1000001000;
    private const uint VkStructureTypePresentInfoKhr = 1000001001;
    private const uint VkStructureTypeXlibSurfaceCreateInfoKhr = 1000004000;
    private const uint VkStructureTypeWaylandSurfaceCreateInfoKhr = 1000006000;

    private const uint VkFormatB8G8R8A8Unorm = 44;
    private const uint VkFormatR8G8B8A8Unorm = 37;
    private const uint VkColorSpaceSrgbNonlinearKhr = 0;
    private const uint VkPresentModeFifoKhr = 2;
    private const uint VkImageUsageColorAttachmentBit = 0x10;
    private const uint VkImageUsageTransferDstBit = 0x02;
    private const uint VkImageUsageTransferSrcBit = 0x01;
    private const uint VkImageTilingOptimal = 0;
    private const uint VkImageLayoutUndefined = 0;
    private const uint VkImageLayoutColorAttachmentOptimal = 2;
    private const uint VkImageLayoutPresentSrcKhr = 1000001002;
    private const uint VkSharingModeExclusive = 0;
    private const uint VkCompositeAlphaOpaqueBitKhr = 0x01;
    private const uint VkCompositeAlphaPreMultipliedBitKhr = 0x02;
    private const uint VkQueueGraphicsBit = 0x01;
    private const uint VkCommandPoolCreateResetCommandBufferBit = 0x02;
    private const uint VkCommandBufferUsageOneTimeSubmitBit = 0x01;
    private const uint VkFenceCreateSignaledBit = 0x01;
    private const uint VkPipelineStageTopOfPipeBit = 0x01;
    private const uint VkPipelineStageColorAttachmentOutputBit = 0x400;
    private const uint VkPipelineStageBottomOfPipeBit = 0x2000;
    private const uint VkAccessColorAttachmentWriteBit = 0x100;
    private const uint VkImageAspectColorBit = 0x01;
    private const uint VkSuboptimalKhr = 1000001003;
    private const int VkErrorOutOfDateKhr = -1000001004;
    private const uint VkApiVersion11 = (1u << 22) | (1u << 12);

    private readonly nint library;
    private readonly delegate* unmanaged[Cdecl]<nint, byte*, nint> vkGetInstanceProcAddr;
    private readonly delegate* unmanaged[Cdecl]<nint, byte*, nint> vkGetDeviceProcAddr;

    private nint instance;
    private ulong surface;
    private nint physicalDevice;
    private nint device;
    private nint queue;
    private uint queueFamilyIndex;
    private ulong swapchain;
    private uint swapchainFormat;
    private uint swapchainUsage;
    private SKColorType skColorType;
    private bool supportsTransparency;
    private uint width;
    private uint height;
    private ulong[] swapchainImages = [];
    private GRBackendRenderTarget?[] renderTargets = [];
    private SKSurface?[] surfaces = [];
    private ulong commandPool;
    private nint commandBuffer;
    private ulong imageAvailable;
    private ulong renderFinished;
    private ulong inFlightFence;
    private GRContext? grContext;
    private bool disposed;

    internal bool IsAvailable => this.grContext is not null && !this.grContext.IsAbandoned;
    internal bool SupportsTransparency => this.supportsTransparency;

    internal static VulkanDirectRenderer? TryCreate(IWindow window, int width, int height)
    {
        if (!OperatingSystem.IsLinux()) return null;
        var native = window.Native;
        if (native is null || (native.X11 is null && native.Wayland is null)) return null;
        try
        {
            var renderer = new VulkanDirectRenderer(native, (uint)Math.Max(1, width), (uint)Math.Max(1, height));
            if (renderer.IsAvailable) return renderer;
            renderer.Dispose();
        }
        catch
        {
        }
        return null;
    }

    private VulkanDirectRenderer(INativeWindow native, uint width, uint height)
    {
        if (!NativeLibrary.TryLoad("libvulkan.so.1", out this.library) && !NativeLibrary.TryLoad("libvulkan.so", out this.library))
        {
            return;
        }
        if (!NativeLibrary.TryGetExport(this.library, "vkGetInstanceProcAddr", out var getInstAddr)
            || !NativeLibrary.TryGetExport(this.library, "vkGetDeviceProcAddr", out var getDevAddr))
        {
            return;
        }
        this.vkGetInstanceProcAddr = (delegate* unmanaged[Cdecl]<nint, byte*, nint>)getInstAddr;
        this.vkGetDeviceProcAddr = (delegate* unmanaged[Cdecl]<nint, byte*, nint>)getDevAddr;

        this.CreateInstance(native.Wayland is not null);
        this.CreateSurface(native);
        this.SelectPhysicalDevice();
        this.CreateDevice();
        this.CreateSyncAndCommandObjects();

        var backend = new GRVkBackendContext
        {
            VkInstance = this.instance,
            VkPhysicalDevice = this.physicalDevice,
            VkDevice = this.device,
            VkQueue = this.queue,
            GraphicsQueueIndex = this.queueFamilyIndex,
            MaxAPIVersion = VkApiVersion11,
            GetProcedureAddress = this.GetProcAddress,
        };
        this.grContext = GRContext.CreateVulkan(backend);
        if (this.grContext is not null)
        {
            this.CreateSwapchain(width, height);
        }
    }

    internal bool Draw(int framebufferWidth, int framebufferHeight, Action<SKCanvas> draw)
    {
        if (this.disposed || !this.IsAvailable) return false;
        var targetWidth = (uint)Math.Max(1, framebufferWidth);
        var targetHeight = (uint)Math.Max(1, framebufferHeight);
        if (this.swapchain == 0 || targetWidth != this.width || targetHeight != this.height)
        {
            this.RecreateSwapchain(targetWidth, targetHeight);
            if (this.swapchain == 0) return false;
        }

        var waitForFences = (delegate* unmanaged[Cdecl]<nint, uint, ulong*, uint, ulong, int>)this.DeviceProc("vkWaitForFences");
        var resetFences = (delegate* unmanaged[Cdecl]<nint, uint, ulong*, int>)this.DeviceProc("vkResetFences");
        var acquireNext = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, ulong, ulong, uint*, int>)this.DeviceProc("vkAcquireNextImageKHR");
        var queuePresent = (delegate* unmanaged[Cdecl]<nint, PresentInfoKhr*, int>)this.DeviceProc("vkQueuePresentKHR");

        var fence = this.inFlightFence;
        _ = waitForFences(this.device, 1, &fence, 1, ulong.MaxValue);

        uint imageIndex = 0;
        var acquireResult = acquireNext(this.device, this.swapchain, ulong.MaxValue, this.imageAvailable, 0, &imageIndex);
        if (acquireResult == VkErrorOutOfDateKhr)
        {
            this.RecreateSwapchain(targetWidth, targetHeight);
            return false;
        }
        if (acquireResult < 0 || imageIndex >= (uint)this.surfaces.Length) return false;

        var surface = this.surfaces[imageIndex];
        if (surface is null) return false;

        _ = resetFences(this.device, 1, &fence);
        this.TransitionImage(this.swapchainImages[imageIndex], VkImageLayoutUndefined, VkImageLayoutColorAttachmentOptimal, this.imageAvailable, 0, 0);

        draw(surface.Canvas);
        surface.Flush(submit: true, synchronous: false);
        this.grContext!.Submit(synchronous: false);

        this.TransitionImage(this.swapchainImages[imageIndex], VkImageLayoutColorAttachmentOptimal, VkImageLayoutPresentSrcKhr, 0, this.renderFinished, this.inFlightFence);

        var swapchain = this.swapchain;
        var waitSemaphore = this.renderFinished;
        var present = new PresentInfoKhr
        {
            SType = VkStructureTypePresentInfoKhr,
            WaitSemaphoreCount = 1,
            PWaitSemaphores = &waitSemaphore,
            SwapchainCount = 1,
            PSwapchains = &swapchain,
            PImageIndices = &imageIndex,
        };
        var presentResult = queuePresent(this.queue, &present);
        if (presentResult == VkErrorOutOfDateKhr || presentResult == (int)VkSuboptimalKhr)
        {
            this.RecreateSwapchain(targetWidth, targetHeight);
        }
        return true;
    }

    public void Dispose()
    {
        if (this.disposed) return;
        this.disposed = true;

        if (this.device != 0)
        {
            var waitIdle = (delegate* unmanaged[Cdecl]<nint, int>)this.DeviceProc("vkDeviceWaitIdle");
            if (waitIdle is not null) _ = waitIdle(this.device);
        }

        this.ReleaseSwapchain();
        this.grContext?.Dispose();
        this.grContext = null;

        if (this.device != 0)
        {
            var destroySemaphore = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)this.DeviceProc("vkDestroySemaphore");
            var destroyFence = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)this.DeviceProc("vkDestroyFence");
            var destroyPool = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)this.DeviceProc("vkDestroyCommandPool");
            var destroyDevice = (delegate* unmanaged[Cdecl]<nint, nint, void>)this.DeviceProc("vkDestroyDevice");
            if (this.imageAvailable != 0 && destroySemaphore is not null) destroySemaphore(this.device, this.imageAvailable, 0);
            if (this.renderFinished != 0 && destroySemaphore is not null) destroySemaphore(this.device, this.renderFinished, 0);
            if (this.inFlightFence != 0 && destroyFence is not null) destroyFence(this.device, this.inFlightFence, 0);
            if (this.commandPool != 0 && destroyPool is not null) destroyPool(this.device, this.commandPool, 0);
            if (destroyDevice is not null) destroyDevice(this.device, 0);
            this.device = 0;
        }

        if (this.instance != 0)
        {
            if (this.surface != 0)
            {
                var destroySurface = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)this.InstanceProc("vkDestroySurfaceKHR");
                if (destroySurface is not null) destroySurface(this.instance, this.surface, 0);
                this.surface = 0;
            }
            var destroyInstance = (delegate* unmanaged[Cdecl]<nint, nint, void>)this.InstanceProc("vkDestroyInstance");
            if (destroyInstance is not null) destroyInstance(this.instance, 0);
            this.instance = 0;
        }

        if (this.library != 0) NativeLibrary.Free(this.library);
    }

    private nint GetProcAddress(string name, nint instanceHandle, nint deviceHandle)
    {
        var utf8 = SilkMarshal.StringToPtr(name);
        try
        {
            if (deviceHandle != 0)
            {
                var proc = this.vkGetDeviceProcAddr(deviceHandle, (byte*)utf8);
                if (proc != 0) return proc;
            }
            return this.vkGetInstanceProcAddr(instanceHandle != 0 ? instanceHandle : this.instance, (byte*)utf8);
        }
        finally
        {
            SilkMarshal.Free(utf8);
        }
    }

    private nint InstanceProc(string name)
    {
        var utf8 = SilkMarshal.StringToPtr(name);
        try { return this.vkGetInstanceProcAddr(this.instance, (byte*)utf8); }
        finally { SilkMarshal.Free(utf8); }
    }

    private nint DeviceProc(string name)
    {
        var utf8 = SilkMarshal.StringToPtr(name);
        try { return this.vkGetDeviceProcAddr(this.device, (byte*)utf8); }
        finally { SilkMarshal.Free(utf8); }
    }

    private void CreateInstance(bool wayland)
    {
        var createInstance = (delegate* unmanaged[Cdecl]<InstanceCreateInfo*, nint, nint*, int>)this.InstanceProc("vkCreateInstance");
        if (createInstance is null) throw new InvalidOperationException("vkCreateInstance unavailable.");

        var appName = SilkMarshal.StringToPtr("Kazeterm");
        var surfaceExt = SilkMarshal.StringToPtr("VK_KHR_surface");
        var platformExt = SilkMarshal.StringToPtr(wayland ? "VK_KHR_wayland_surface" : "VK_KHR_xlib_surface");
        try
        {
            var appInfo = new ApplicationInfo
            {
                SType = VkStructureTypeApplicationInfo,
                PApplicationName = (byte*)appName,
                ApiVersion = VkApiVersion11,
            };
            var extensions = stackalloc byte*[2];
            extensions[0] = (byte*)surfaceExt;
            extensions[1] = (byte*)platformExt;
            var info = new InstanceCreateInfo
            {
                SType = VkStructureTypeInstanceCreateInfo,
                PApplicationInfo = &appInfo,
                EnabledExtensionCount = 2,
                PpEnabledExtensionNames = extensions,
            };
            nint inst = 0;
            ThrowIfFailed(createInstance(&info, 0, &inst), "vkCreateInstance");
            this.instance = inst;
        }
        finally
        {
            SilkMarshal.Free(appName);
            SilkMarshal.Free(surfaceExt);
            SilkMarshal.Free(platformExt);
        }
    }

    private void CreateSurface(INativeWindow native)
    {
        ulong created = 0;
        if (native.Wayland is { } wayland)
        {
            var createWayland = (delegate* unmanaged[Cdecl]<nint, WaylandSurfaceCreateInfoKhr*, nint, ulong*, int>)this.InstanceProc("vkCreateWaylandSurfaceKHR");
            if (createWayland is null) throw new InvalidOperationException("vkCreateWaylandSurfaceKHR unavailable.");
            var info = new WaylandSurfaceCreateInfoKhr
            {
                SType = VkStructureTypeWaylandSurfaceCreateInfoKhr,
                Display = wayland.Display,
                Surface = wayland.Surface,
            };
            ThrowIfFailed(createWayland(this.instance, &info, 0, &created), "vkCreateWaylandSurfaceKHR");
        }
        else if (native.X11 is { } x11)
        {
            var createXlib = (delegate* unmanaged[Cdecl]<nint, XlibSurfaceCreateInfoKhr*, nint, ulong*, int>)this.InstanceProc("vkCreateXlibSurfaceKHR");
            if (createXlib is null) throw new InvalidOperationException("vkCreateXlibSurfaceKHR unavailable.");
            var info = new XlibSurfaceCreateInfoKhr
            {
                SType = VkStructureTypeXlibSurfaceCreateInfoKhr,
                Dpy = x11.Display,
                Window = (nuint)x11.Window,
            };
            ThrowIfFailed(createXlib(this.instance, &info, 0, &created), "vkCreateXlibSurfaceKHR");
        }
        this.surface = created;
    }

    private void SelectPhysicalDevice()
    {
        var enumerate = (delegate* unmanaged[Cdecl]<nint, uint*, nint*, int>)this.InstanceProc("vkEnumeratePhysicalDevices");
        var getQueues = (delegate* unmanaged[Cdecl]<nint, uint*, QueueFamilyProperties*, void>)this.InstanceProc("vkGetPhysicalDeviceQueueFamilyProperties");
        var getSupport = (delegate* unmanaged[Cdecl]<nint, uint, ulong, uint*, int>)this.InstanceProc("vkGetPhysicalDeviceSurfaceSupportKHR");

        uint count = 0;
        ThrowIfFailed(enumerate(this.instance, &count, null), "vkEnumeratePhysicalDevices");
        if (count == 0) throw new InvalidOperationException("No Vulkan physical devices.");
        var devices = new nint[count];
        fixed (nint* ptr = devices) ThrowIfFailed(enumerate(this.instance, &count, ptr), "vkEnumeratePhysicalDevices");

        foreach (var candidate in devices)
        {
            uint qCount = 0;
            getQueues(candidate, &qCount, null);
            if (qCount == 0) continue;
            var props = new QueueFamilyProperties[qCount];
            fixed (QueueFamilyProperties* qPtr = props) getQueues(candidate, &qCount, qPtr);
            for (uint index = 0; index < qCount; index++)
            {
                if ((props[index].QueueFlags & VkQueueGraphicsBit) == 0) continue;
                uint supported = 0;
                if (getSupport(candidate, index, this.surface, &supported) >= 0 && supported != 0)
                {
                    this.physicalDevice = candidate;
                    this.queueFamilyIndex = index;
                    return;
                }
            }
        }
        throw new InvalidOperationException("No Vulkan graphics+present queue family found.");
    }

    private void CreateDevice()
    {
        var createDevice = (delegate* unmanaged[Cdecl]<nint, DeviceCreateInfo*, nint, nint*, int>)this.InstanceProc("vkCreateDevice");
        var getQueue = (delegate* unmanaged[Cdecl]<nint, uint, uint, nint*, void>)this.InstanceProc("vkGetDeviceQueue");
        var swapchainExt = SilkMarshal.StringToPtr("VK_KHR_swapchain");
        try
        {
            float priority = 1.0f;
            var queueInfo = new DeviceQueueCreateInfo
            {
                SType = VkStructureTypeDeviceQueueCreateInfo,
                QueueFamilyIndex = this.queueFamilyIndex,
                QueueCount = 1,
                PQueuePriorities = &priority,
            };
            var extensions = stackalloc byte*[1];
            extensions[0] = (byte*)swapchainExt;
            var deviceInfo = new DeviceCreateInfo
            {
                SType = VkStructureTypeDeviceCreateInfo,
                QueueCreateInfoCount = 1,
                PQueueCreateInfos = &queueInfo,
                EnabledExtensionCount = 1,
                PpEnabledExtensionNames = extensions,
            };
            nint dev = 0;
            ThrowIfFailed(createDevice(this.physicalDevice, &deviceInfo, 0, &dev), "vkCreateDevice");
            this.device = dev;
            nint q = 0;
            getQueue(this.device, this.queueFamilyIndex, 0, &q);
            this.queue = q;
        }
        finally
        {
            SilkMarshal.Free(swapchainExt);
        }
    }

    private void CreateSyncAndCommandObjects()
    {
        var createPool = (delegate* unmanaged[Cdecl]<nint, CommandPoolCreateInfo*, nint, ulong*, int>)this.DeviceProc("vkCreateCommandPool");
        var allocCmd = (delegate* unmanaged[Cdecl]<nint, CommandBufferAllocateInfo*, nint*, int>)this.DeviceProc("vkAllocateCommandBuffers");
        var createSem = (delegate* unmanaged[Cdecl]<nint, SemaphoreCreateInfo*, nint, ulong*, int>)this.DeviceProc("vkCreateSemaphore");
        var createFence = (delegate* unmanaged[Cdecl]<nint, FenceCreateInfo*, nint, ulong*, int>)this.DeviceProc("vkCreateFence");

        var poolInfo = new CommandPoolCreateInfo
        {
            SType = VkStructureTypeCommandPoolCreateInfo,
            Flags = VkCommandPoolCreateResetCommandBufferBit,
            QueueFamilyIndex = this.queueFamilyIndex,
        };
        ulong pool = 0;
        ThrowIfFailed(createPool(this.device, &poolInfo, 0, &pool), "vkCreateCommandPool");
        this.commandPool = pool;

        var allocInfo = new CommandBufferAllocateInfo
        {
            SType = VkStructureTypeCommandBufferAllocateInfo,
            CommandPool = this.commandPool,
            Level = 0,
            CommandBufferCount = 1,
        };
        nint cmd = 0;
        ThrowIfFailed(allocCmd(this.device, &allocInfo, &cmd), "vkAllocateCommandBuffers");
        this.commandBuffer = cmd;

        var semInfo = new SemaphoreCreateInfo { SType = VkStructureTypeSemaphoreCreateInfo };
        ulong s1 = 0, s2 = 0;
        ThrowIfFailed(createSem(this.device, &semInfo, 0, &s1), "vkCreateSemaphore");
        ThrowIfFailed(createSem(this.device, &semInfo, 0, &s2), "vkCreateSemaphore");
        this.imageAvailable = s1;
        this.renderFinished = s2;

        var fenceInfo = new FenceCreateInfo { SType = VkStructureTypeFenceCreateInfo, Flags = VkFenceCreateSignaledBit };
        ulong f = 0;
        ThrowIfFailed(createFence(this.device, &fenceInfo, 0, &f), "vkCreateFence");
        this.inFlightFence = f;
    }

    private void RecreateSwapchain(uint width, uint height)
    {
        var waitIdle = (delegate* unmanaged[Cdecl]<nint, int>)this.DeviceProc("vkDeviceWaitIdle");
        _ = waitIdle(this.device);
        this.ReleaseSwapchain();
        this.CreateSwapchain(width, height);
    }

    private void CreateSwapchain(uint width, uint height)
    {
        var getCaps = (delegate* unmanaged[Cdecl]<nint, ulong, SurfaceCapabilitiesKhr*, int>)this.InstanceProc("vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
        var getFormats = (delegate* unmanaged[Cdecl]<nint, ulong, uint*, SurfaceFormatKhr*, int>)this.InstanceProc("vkGetPhysicalDeviceSurfaceFormatsKHR");
        var createSwapchain = (delegate* unmanaged[Cdecl]<nint, SwapchainCreateInfoKhr*, nint, ulong*, int>)this.DeviceProc("vkCreateSwapchainKHR");
        var getImages = (delegate* unmanaged[Cdecl]<nint, ulong, uint*, ulong*, int>)this.DeviceProc("vkGetSwapchainImagesKHR");

        SurfaceCapabilitiesKhr caps = default;
        ThrowIfFailed(getCaps(this.physicalDevice, this.surface, &caps), "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");

        uint fmtCount = 0;
        ThrowIfFailed(getFormats(this.physicalDevice, this.surface, &fmtCount, null), "vkGetPhysicalDeviceSurfaceFormatsKHR");
        var formats = new SurfaceFormatKhr[fmtCount];
        fixed (SurfaceFormatKhr* fPtr = formats) ThrowIfFailed(getFormats(this.physicalDevice, this.surface, &fmtCount, fPtr), "vkGetPhysicalDeviceSurfaceFormatsKHR");

        this.swapchainFormat = VkFormatB8G8R8A8Unorm;
        this.skColorType = SKColorType.Bgra8888;
        uint colorSpace = VkColorSpaceSrgbNonlinearKhr;
        var matched = false;
        foreach (var candidate in formats)
        {
            if (candidate.Format == VkFormatB8G8R8A8Unorm)
            {
                this.swapchainFormat = candidate.Format;
                this.skColorType = SKColorType.Bgra8888;
                colorSpace = candidate.ColorSpace;
                matched = true;
                break;
            }
            if (candidate.Format == VkFormatR8G8B8A8Unorm && !matched)
            {
                this.swapchainFormat = candidate.Format;
                this.skColorType = SKColorType.Rgba8888;
                colorSpace = candidate.ColorSpace;
                matched = true;
            }
        }
        if (!matched) throw new InvalidOperationException("No compatible UNORM Vulkan swapchain format.");

        var extentWidth = caps.CurrentExtent.Width != uint.MaxValue ? caps.CurrentExtent.Width : Math.Clamp(width, caps.MinImageExtent.Width, caps.MaxImageExtent.Width);
        var extentHeight = caps.CurrentExtent.Height != uint.MaxValue ? caps.CurrentExtent.Height : Math.Clamp(height, caps.MinImageExtent.Height, caps.MaxImageExtent.Height);
        var imageCount = Math.Max(caps.MinImageCount, 2u);
        if (caps.MaxImageCount > 0) imageCount = Math.Min(imageCount, caps.MaxImageCount);

        var alpha = (caps.SupportedCompositeAlpha & VkCompositeAlphaPreMultipliedBitKhr) != 0
            ? VkCompositeAlphaPreMultipliedBitKhr
            : VkCompositeAlphaOpaqueBitKhr;
        this.supportsTransparency = alpha == VkCompositeAlphaPreMultipliedBitKhr;
        this.swapchainUsage = VkImageUsageColorAttachmentBit | (caps.SupportedUsageFlags & (VkImageUsageTransferDstBit | VkImageUsageTransferSrcBit));

        var info = new SwapchainCreateInfoKhr
        {
            SType = VkStructureTypeSwapchainCreateInfoKhr,
            Surface = this.surface,
            MinImageCount = imageCount,
            ImageFormat = this.swapchainFormat,
            ImageColorSpace = colorSpace,
            ImageExtent = new Extent2D { Width = extentWidth, Height = extentHeight },
            ImageArrayLayers = 1,
            ImageUsage = this.swapchainUsage,
            ImageSharingMode = VkSharingModeExclusive,
            PreTransform = caps.CurrentTransform,
            CompositeAlpha = alpha,
            PresentMode = VkPresentModeFifoKhr,
            Clipped = 1,
        };
        ulong created = 0;
        ThrowIfFailed(createSwapchain(this.device, &info, 0, &created), "vkCreateSwapchainKHR");
        this.swapchain = created;
        this.width = extentWidth;
        this.height = extentHeight;

        uint actualCount = 0;
        ThrowIfFailed(getImages(this.device, this.swapchain, &actualCount, null), "vkGetSwapchainImagesKHR");
        this.swapchainImages = new ulong[actualCount];
        fixed (ulong* imgPtr = this.swapchainImages) ThrowIfFailed(getImages(this.device, this.swapchain, &actualCount, imgPtr), "vkGetSwapchainImagesKHR");

        this.renderTargets = new GRBackendRenderTarget?[actualCount];
        this.surfaces = new SKSurface?[actualCount];
        for (var index = 0; index < actualCount; index++)
        {
            var imageInfo = new GRVkImageInfo
            {
                Image = this.swapchainImages[index],
                ImageTiling = VkImageTilingOptimal,
                ImageLayout = VkImageLayoutColorAttachmentOptimal,
                Format = this.swapchainFormat,
                ImageUsageFlags = this.swapchainUsage,
                SampleCount = 1,
                LevelCount = 1,
                CurrentQueueFamily = this.queueFamilyIndex,
                SharingMode = VkSharingModeExclusive,
            };
            var target = new GRBackendRenderTarget((int)extentWidth, (int)extentHeight, imageInfo);
            var skSurface = SKSurface.Create(this.grContext!, target, GRSurfaceOrigin.TopLeft, this.skColorType);
            if (skSurface is null)
            {
                target.Dispose();
                throw new InvalidOperationException("Could not create Skia Vulkan swapchain surface.");
            }
            this.renderTargets[index] = target;
            this.surfaces[index] = skSurface;
        }
    }

    private void ReleaseSwapchain()
    {
        this.grContext?.Flush(submit: true, synchronous: true);
        for (var index = 0; index < this.surfaces.Length; index++)
        {
            this.surfaces[index]?.Dispose();
            this.surfaces[index] = null;
            this.renderTargets[index]?.Dispose();
            this.renderTargets[index] = null;
        }
        this.surfaces = [];
        this.renderTargets = [];
        this.swapchainImages = [];
        if (this.swapchain != 0 && this.device != 0)
        {
            var destroy = (delegate* unmanaged[Cdecl]<nint, ulong, nint, void>)this.DeviceProc("vkDestroySwapchainKHR");
            if (destroy is not null) destroy(this.device, this.swapchain, 0);
            this.swapchain = 0;
        }
    }

    private void TransitionImage(ulong image, uint oldLayout, uint newLayout, ulong waitSemaphore, ulong signalSemaphore, ulong fence)
    {
        var resetCmd = (delegate* unmanaged[Cdecl]<nint, uint, int>)this.DeviceProc("vkResetCommandBuffer");
        var beginCmd = (delegate* unmanaged[Cdecl]<nint, CommandBufferBeginInfo*, int>)this.DeviceProc("vkBeginCommandBuffer");
        var barrierCmd = (delegate* unmanaged[Cdecl]<nint, uint, uint, uint, uint, void*, uint, void*, uint, ImageMemoryBarrier*, void>)this.DeviceProc("vkCmdPipelineBarrier");
        var endCmd = (delegate* unmanaged[Cdecl]<nint, int>)this.DeviceProc("vkEndCommandBuffer");
        var submitCmd = (delegate* unmanaged[Cdecl]<nint, uint, SubmitInfo*, ulong, int>)this.DeviceProc("vkQueueSubmit");

        _ = resetCmd(this.commandBuffer, 0);
        var begin = new CommandBufferBeginInfo { SType = VkStructureTypeCommandBufferBeginInfo, Flags = VkCommandBufferUsageOneTimeSubmitBit };
        _ = beginCmd(this.commandBuffer, &begin);

        var barrier = new ImageMemoryBarrier
        {
            SType = VkStructureTypeImageMemoryBarrier,
            SrcAccessMask = oldLayout == VkImageLayoutColorAttachmentOptimal ? VkAccessColorAttachmentWriteBit : 0,
            DstAccessMask = newLayout == VkImageLayoutColorAttachmentOptimal ? VkAccessColorAttachmentWriteBit : 0,
            OldLayout = oldLayout,
            NewLayout = newLayout,
            SrcQueueFamilyIndex = uint.MaxValue,
            DstQueueFamilyIndex = uint.MaxValue,
            Image = image,
            SubresourceRange = new ImageSubresourceRange { AspectMask = VkImageAspectColorBit, LevelCount = 1, LayerCount = 1 },
        };
        var srcStage = oldLayout == VkImageLayoutColorAttachmentOptimal ? VkPipelineStageColorAttachmentOutputBit : VkPipelineStageTopOfPipeBit;
        var dstStage = newLayout == VkImageLayoutColorAttachmentOptimal ? VkPipelineStageColorAttachmentOutputBit : VkPipelineStageBottomOfPipeBit;
        barrierCmd(this.commandBuffer, srcStage, dstStage, 0, 0, null, 0, null, 1, &barrier);
        _ = endCmd(this.commandBuffer);

        var cmd = this.commandBuffer;
        var waitStage = VkPipelineStageColorAttachmentOutputBit;
        var submit = new SubmitInfo
        {
            SType = VkStructureTypeSubmitInfo,
            WaitSemaphoreCount = waitSemaphore != 0 ? 1u : 0u,
            PWaitSemaphores = waitSemaphore != 0 ? &waitSemaphore : null,
            PWaitDstStageMask = waitSemaphore != 0 ? &waitStage : null,
            CommandBufferCount = 1,
            PCommandBuffers = &cmd,
            SignalSemaphoreCount = signalSemaphore != 0 ? 1u : 0u,
            PSignalSemaphores = signalSemaphore != 0 ? &signalSemaphore : null,
        };
        _ = submitCmd(this.queue, 1, &submit, fence);
    }

    private static void ThrowIfFailed(int result, string operation)
    {
        if (result < 0) throw new InvalidOperationException($"Vulkan call {operation} failed: {result}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ApplicationInfo
    {
        public uint SType;
        public nint PNext;
        public byte* PApplicationName;
        public uint ApplicationVersion;
        public byte* PEngineName;
        public uint EngineVersion;
        public uint ApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InstanceCreateInfo
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public ApplicationInfo* PApplicationInfo;
        public uint EnabledLayerCount;
        public byte** PpEnabledLayerNames;
        public uint EnabledExtensionCount;
        public byte** PpEnabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XlibSurfaceCreateInfoKhr
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public nint Dpy;
        public nuint Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaylandSurfaceCreateInfoKhr
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public nint Display;
        public nint Surface;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Extent3D { public uint Width, Height, Depth; }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueueFamilyProperties
    {
        public uint QueueFlags;
        public uint QueueCount;
        public uint TimestampValidBits;
        public Extent3D MinImageTransferGranularity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceQueueCreateInfo
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public uint QueueFamilyIndex;
        public uint QueueCount;
        public float* PQueuePriorities;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceCreateInfo
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public uint QueueCreateInfoCount;
        public DeviceQueueCreateInfo* PQueueCreateInfos;
        public uint EnabledLayerCount;
        public byte** PpEnabledLayerNames;
        public uint EnabledExtensionCount;
        public byte** PpEnabledExtensionNames;
        public nint PEnabledFeatures;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommandPoolCreateInfo
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public uint QueueFamilyIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommandBufferAllocateInfo
    {
        public uint SType;
        public nint PNext;
        public ulong CommandPool;
        public uint Level;
        public uint CommandBufferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommandBufferBeginInfo
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public nint PInheritanceInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SemaphoreCreateInfo { public uint SType; public nint PNext; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FenceCreateInfo { public uint SType; public nint PNext; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Extent2D { public uint Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SurfaceCapabilitiesKhr
    {
        public uint MinImageCount;
        public uint MaxImageCount;
        public Extent2D CurrentExtent;
        public Extent2D MinImageExtent;
        public Extent2D MaxImageExtent;
        public uint MaxImageArrayLayers;
        public uint SupportedTransforms;
        public uint CurrentTransform;
        public uint SupportedCompositeAlpha;
        public uint SupportedUsageFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SurfaceFormatKhr { public uint Format; public uint ColorSpace; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SwapchainCreateInfoKhr
    {
        public uint SType;
        public nint PNext;
        public uint Flags;
        public ulong Surface;
        public uint MinImageCount;
        public uint ImageFormat;
        public uint ImageColorSpace;
        public Extent2D ImageExtent;
        public uint ImageArrayLayers;
        public uint ImageUsage;
        public uint ImageSharingMode;
        public uint QueueFamilyIndexCount;
        public uint* PQueueFamilyIndices;
        public uint PreTransform;
        public uint CompositeAlpha;
        public uint PresentMode;
        public uint Clipped;
        public ulong OldSwapchain;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageSubresourceRange
    {
        public uint AspectMask;
        public uint BaseMipLevel;
        public uint LevelCount;
        public uint BaseArrayLayer;
        public uint LayerCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageMemoryBarrier
    {
        public uint SType;
        public nint PNext;
        public uint SrcAccessMask;
        public uint DstAccessMask;
        public uint OldLayout;
        public uint NewLayout;
        public uint SrcQueueFamilyIndex;
        public uint DstQueueFamilyIndex;
        public ulong Image;
        public ImageSubresourceRange SubresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SubmitInfo
    {
        public uint SType;
        public nint PNext;
        public uint WaitSemaphoreCount;
        public ulong* PWaitSemaphores;
        public uint* PWaitDstStageMask;
        public uint CommandBufferCount;
        public nint* PCommandBuffers;
        public uint SignalSemaphoreCount;
        public ulong* PSignalSemaphores;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PresentInfoKhr
    {
        public uint SType;
        public nint PNext;
        public uint WaitSemaphoreCount;
        public ulong* PWaitSemaphores;
        public uint SwapchainCount;
        public ulong* PSwapchains;
        public uint* PImageIndices;
        public int* PResults;
    }
}
