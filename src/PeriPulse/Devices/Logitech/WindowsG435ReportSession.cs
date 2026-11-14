using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PeriPulse.Devices.Logitech;

internal sealed class WindowsG435ReportSession(SafeFileHandle handle) : IG435ReportSession
{
    // HIDClass uses a direct-output control call for GET_FEATURE (function 100).
    private const uint GetFeatureReport = (0x0b << 16) | (100 << 2) | 2;
    private static readonly TimeSpan IoTimeout = TimeSpan.FromMilliseconds(800);

    public void WriteOutput(byte[] report)
    {
        if (Transfer(report, ReportOperation.Write, IoTimeout) != report.Length)
            throw new IOException("Output report записан не полностью.");
    }

    public byte[] ReadInput(TimeSpan timeout)
    {
        var report = new byte[8];
        return report[..Transfer(report, ReportOperation.Read, timeout)];
    }

    public byte[] ReadFeature()
    {
        var report = new byte[64];
        report[0] = 6;
        return report[..Transfer(report, ReportOperation.GetFeature, IoTimeout)];
    }

    public void Dispose() => handle.Dispose();

    private int Transfer(byte[] report, ReportOperation operation, TimeSpan timeout)
    {
        using var completed = new EventWaitHandle(false, EventResetMode.ManualReset);
        var buffer = GCHandle.Alloc(report, GCHandleType.Pinned);
        var overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<Overlapped>());
        try
        {
            Marshal.StructureToPtr(new Overlapped { Event = completed.SafeWaitHandle.DangerousGetHandle() }, overlapped, false);
            nint data = buffer.AddrOfPinnedObject();
            uint length = (uint)report.Length;
            uint transferred;
            bool immediate = operation switch
            {
                ReportOperation.Read => ReadFile(handle, data, length, out transferred, overlapped),
                ReportOperation.Write => WriteFile(handle, data, length, out transferred, overlapped),
                _ => DeviceIoControl(handle, GetFeatureReport, data, length, data, length, out transferred, overlapped)
            };
            if (immediate)
                return (int)transferred;

            int error = Marshal.GetLastPInvokeError();
            if (error != 997) // ERROR_IO_PENDING
                throw new IOException($"HID {operation}, код Windows {error}.");

            if (!completed.WaitOne(timeout))
            {
                _ = CancelIoEx(handle, overlapped);
                // CancelIoEx only requests cancellation. Retain the native buffers until it completes.
                _ = GetOverlappedResult(handle, overlapped, out _, true);
                throw new TimeoutException($"Истекло время HID {operation}.");
            }

            if (!GetOverlappedResult(handle, overlapped, out transferred, false))
                throw new IOException($"HID {operation}, код Windows {Marshal.GetLastPInvokeError()}.");
            return (int)transferred;
        }
        finally
        {
            Marshal.FreeHGlobal(overlapped);
            buffer.Free();
        }
    }

    private enum ReportOperation { Read, Write, GetFeature }

    [StructLayout(LayoutKind.Sequential)]
    private struct Overlapped
    {
        public nuint Internal, InternalHigh;
        public uint Offset, OffsetHigh;
        public nint Event;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle file, nint buffer, uint length, out uint transferred, nint overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(SafeFileHandle file, nint buffer, uint length, out uint transferred, nint overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint control, nint input, uint inputLength,
        nint output, uint outputLength, out uint transferred, nint overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(SafeFileHandle file, nint overlapped, out uint transferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle file, nint overlapped);
}
