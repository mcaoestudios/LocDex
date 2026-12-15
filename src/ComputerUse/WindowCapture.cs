using System.IO;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using WinRT;

namespace LocDex;

// Windows Graphics Capture binds to the selected HWND, including when covered.
// Never substitute a desktop crop if the compositor refuses the capture.
internal static class WindowCapture
{
    [ComImport,Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICaptureInterop { nint CreateForWindow(nint hwnd,in Guid iid); }

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter,int driver,nint module,uint flags,
        nint levels,uint count,uint version,out nint device,out int level,out nint context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi,out nint device);

    static IDirect3DDevice Device()
    {
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0,1,0,32,0,0,7,out var d,out _,out var context));
        nint dxgi=0,winrt=0;
        try
        {
            Guid iid=new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d,in iid,out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi,out winrt));
            return MarshalInterface<IDirect3DDevice>.FromAbi(winrt);
        }
        finally
        {
            if(winrt!=0)Marshal.Release(winrt);
            if(dxgi!=0)Marshal.Release(dxgi);
            Marshal.Release(context);
            Marshal.Release(d);
        }
    }

    internal static async Task<byte[]> Read(nint handle,int width,int height,CancellationToken ct)
    {
        if(!GraphicsCaptureSession.IsSupported() || width<=0 || height<=0 || (long)width*height>16000000)
            throw new InvalidOperationException("Window cannot be captured.");
        Guid id=new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
        var ptr=GraphicsCaptureItem.As<ICaptureInterop>().CreateForWindow(handle,id);
        GraphicsCaptureItem item;
        try {item=GraphicsCaptureItem.FromAbi(ptr);}
        finally {Marshal.Release(ptr);}
        using var device=Device();
        using var pool=Direct3D11CaptureFramePool.CreateFreeThreaded(device,DirectXPixelFormat.B8G8R8A8UIntNormalized,1,item.Size);
        using var session=pool.CreateCaptureSession(item);
        var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived+=(_,_)=>ready.TrySetResult();
        session.IsCursorCaptureEnabled=false;
        session.StartCapture();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(4),ct);
        using var frame=pool.TryGetNextFrame();
        if(frame==null || frame.ContentSize.Width!=width || frame.ContentSize.Height!=height)
            throw new InvalidOperationException("Window size changed.");
        using var bitmap=await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
        using var stream=new InMemoryRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        ct.ThrowIfCancellationRequested();
        if(stream.Size>8*1024*1024)throw new InvalidDataException("Window image too large.");
        using var reader=new DataReader(stream.GetInputStreamAt(0));
        var bytes=new byte[stream.Size];
        await reader.LoadAsync((uint)bytes.Length);
        reader.ReadBytes(bytes);
        return bytes;
    }
}
