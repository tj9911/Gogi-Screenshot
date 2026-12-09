using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace GogiScreenshot;

internal sealed class CaptureException(string messageKey) : Exception(messageKey)
{
    public string MessageKey { get; } = messageKey;
}

internal static class DesktopCapture
{
    public static GraphicsCaptureItem MonitorAtCursor() => CaptureMonitor(MonitorFromPoint(Cursor.Position, 2));

    public static async Task<(byte[] Png, int MonitorCount)> TakeAllMonitorsPngAsync()
    {
        var monitors = ActiveMonitors();
        var png = await DesktopComposite.StitchPngAsync(monitors.Select(monitor => monitor.Bounds).ToArray(), index =>
        {
            var monitor = monitors[index];
            var item = CaptureMonitor(monitor.Handle);
            var size = item.Size;
            if (size.Width != monitor.Bounds.Width || size.Height != monitor.Bounds.Height)
                throw new CaptureException("windows_capture_layout_changed");
            return TakePngAsync(item);
        });
        if (!monitors.SequenceEqual(ActiveMonitors()))
            throw new CaptureException("windows_capture_layout_changed");
        return (png, monitors.Length);
    }

    private static GraphicsCaptureItem CaptureMonitor(nint monitor)
    {
        if (monitor == IntPtr.Zero) throw new CaptureException("windows_capture_missing");
        var factory = WinRT.ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop = factory.AsInterface<ICaptureInterop>();
        var type = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        var pointer = interop.CreateForMonitor(monitor, in type);
        try { return GraphicsCaptureItem.FromAbi(pointer); }
        finally { Marshal.Release(pointer); }
    }

    private static Monitor[] ActiveMonitors()
    {
        const int activeMonitorCount = 80; // SM_CMONITORS excludes invisible mirroring pseudo-monitors.
        var monitors = new List<Monitor>();
        bool AddMonitor(nint monitor, nint device, ref MonitorRectangle rect, nint data)
        {
            monitors.Add(new Monitor(monitor, Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom)));
            return true;
        }
        if (!EnumDisplayMonitors(0, 0, AddMonitor, 0) || monitors.Count == 0 ||
            monitors.Count != GetSystemMetrics(activeMonitorCount))
            throw new CaptureException("windows_capture_all_failed");
        return monitors.OrderBy(monitor => monitor.Handle.ToInt64()).ToArray();
    }

    private readonly record struct Monitor(nint Handle, Rectangle Bounds);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorRectangle
    {
        public int Left, Top, Right, Bottom;
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool MonitorCallback(nint monitor, nint device, ref MonitorRectangle bounds, nint data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint device, nint clip, MonitorCallback callback, nint data);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(Point point, uint flags);

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureInterop
    {
        nint CreateForWindow(nint window, in Guid type);
        nint CreateForMonitor(nint monitor, in Guid type);
    }

    public static async Task<byte[]> TakePngAsync(GraphicsCaptureItem item)
    {
        using var bitmap = await TakeBitmapAsync(item);
        using var buffer = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, buffer);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        using var stream = buffer.AsStreamForRead();
        stream.Position = 0;
        var png = new byte[checked((int)stream.Length)];
        await stream.ReadExactlyAsync(png);
        return png;
    }

    private static async Task<SoftwareBitmap> TakeBitmapAsync(GraphicsCaptureItem item)
    {
        var size = item.Size;
        if (size.Width <= 0 || size.Height <= 0)
            throw new CaptureException("windows_capture_missing");
        if (size.Width > DesktopComposite.MaxSide || size.Height > DesktopComposite.MaxSide ||
            (long)size.Width * size.Height > DesktopComposite.MaxPixels)
            throw new CaptureException("error_large_image");

        using var device = D3dDevice.Create();
        using var frames = Direct3D11CaptureFramePool.CreateFreeThreaded(
            device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
        using var session = frames.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void FrameArrived(Direct3D11CaptureFramePool sender, object args) => ready.TrySetResult();
        void SourceClosed(GraphicsCaptureItem sender, object args) =>
            ready.TrySetException(new CaptureException("windows_capture_missing"));

        frames.FrameArrived += FrameArrived;
        item.Closed += SourceClosed;
        try
        {
            session.StartCapture();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                await ready.Task.WaitAsync(limit.Token);
                using var frame = frames.TryGetNextFrame()
                    ?? throw new CaptureException("windows_capture_missing");
                var actual = frame.ContentSize;
                if (actual.Width != size.Width || actual.Height != size.Height)
                    throw new CaptureException("windows_capture_resized");
                return await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore)
                    .AsTask(limit.Token);
            }
            catch (OperationCanceledException)
            {
                throw new CaptureException("error_frame_timeout");
            }
        }
        finally
        {
            item.Closed -= SourceClosed;
            frames.FrameArrived -= FrameArrived;
        }
    }
}

internal static class D3dDevice
{
    private const uint BgraSupport = 0x20;
    private const uint SdkVersion = 7;

    public static IDirect3DDevice Create()
    {
        const uint hardware = 1;
        const uint warp = 5;
        var hr = D3D11CreateDevice(0, hardware, 0, BgraSupport, 0, 0, SdkVersion, out var native, 0, 0);
        if (hr < 0)
            hr = D3D11CreateDevice(0, warp, 0, BgraSupport, 0, 0, SdkVersion, out native, 0, 0);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            var dxgiDeviceId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(native, ref dxgiDeviceId, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try { return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        finally { Marshal.Release(native); }
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(nint adapter, uint driverType, nint software, uint flags,
        nint featureLevels, uint featureLevelCount, uint sdkVersion, out nint device,
        nint chosenFeatureLevel, nint immediateContext);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);
}
