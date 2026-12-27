using helengine.directx9;
using SharpDX.Direct3D9;
using System.Drawing.Imaging;

namespace XenonRuntime;

// Only read our own offscreen test target. Never inspect a desktop or other windows.
sealed class ReviewRenderer(string? preview) : DirectX9Renderer3D
{
    bool saved;
    protected override void OnUnpresentedFrame(DirectX9Surface surface)
    {
        if (preview == null || saved) return;
        using var target=surface.Device.GetRenderTarget(0);
        var desc=target.Description;
        if (desc.Format is not (Format.X8R8G8B8 or Format.A8R8G8B8))
            throw new InvalidDataException("Unexpected preview format.");
        using var system=Surface.CreateOffscreenPlain(surface.Device,desc.Width,desc.Height,desc.Format,Pool.SystemMemory);
        surface.Device.GetRenderTargetData(target,system);
        var locked=system.LockRectangle(LockFlags.ReadOnly);
        try
        {
            using var frame=new Bitmap(desc.Width,desc.Height,locked.Pitch,PixelFormat.Format32bppRgb,locked.DataPointer);
            using var stream=new FileStream(preview,FileMode.CreateNew,FileAccess.Write);
            frame.Save(stream,ImageFormat.Png);
            saved=true;
        }
        finally { system.UnlockRectangle(); }
    }
}
