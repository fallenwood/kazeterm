namespace Kaze.Rendering;

using System.Runtime.InteropServices;

internal sealed unsafe class WindowsDirectComposition : IDisposable
{
    private static readonly Guid DeviceId = new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
    private nint device;
    private nint target;
    private nint visual;

    internal WindowsDirectComposition(nint window)
    {
        if (window == 0) throw new ArgumentException("A window is required for DirectComposition.", nameof(window));
        var deviceId = DeviceId;
        var result = DCompositionCreateDevice2(0, ref deviceId, out this.device);
        ThrowIfFailed(result, "creating the DirectComposition device");
        try
        {
            // IDCompositionDevice vtable: Commit (3), CreateTargetForHwnd (6), CreateVisual (7).
            var createTarget = ((delegate* unmanaged[Stdcall]<nint, nint, int, out nint, int>*)*(void**)this.device)[6];
            ThrowIfFailed(createTarget(this.device, window, 1, out this.target), "binding the DirectComposition target");
            var createVisual = ((delegate* unmanaged[Stdcall]<nint, out nint, int>*)*(void**)this.device)[7];
            ThrowIfFailed(createVisual(this.device, out this.visual), "creating the DirectComposition visual");
        }
        catch
        {
            this.Dispose();
            throw;
        }
    }

    internal void Attach(nint content)
    {
        // IDCompositionVisual::SetContent (15) and IDCompositionTarget::SetRoot (3).
        var setContent = ((delegate* unmanaged[Stdcall]<nint, nint, int>*)*(void**)this.visual)[15];
        ThrowIfFailed(setContent(this.visual, content), "setting the DirectComposition content");
        var setRoot = ((delegate* unmanaged[Stdcall]<nint, nint, int>*)*(void**)this.target)[3];
        ThrowIfFailed(setRoot(this.target, this.visual), "setting the DirectComposition root");
        var commit = ((delegate* unmanaged[Stdcall]<nint, int>*)*(void**)this.device)[3];
        ThrowIfFailed(commit(this.device), "committing the DirectComposition tree");
    }

    public void Dispose()
    {
        Release(ref this.visual);
        Release(ref this.target);
        Release(ref this.device);
    }

    private static void Release(ref nint instance)
    {
        if (instance == 0) return;
        var release = ((delegate* unmanaged[Stdcall]<nint, uint>*)*(void**)instance)[2];
        _ = release(instance);
        instance = 0;
    }

    private static void ThrowIfFailed(int result, string operation)
    {
        if (result < 0) throw new InvalidOperationException($"Windows failed while {operation}: 0x{(uint)result:x8}", Marshal.GetExceptionForHR(result));
    }

    [DllImport("dcomp.dll")]
    private static extern int DCompositionCreateDevice2(nint renderingDevice, ref Guid iid, out nint device);
}
