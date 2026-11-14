using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PeriPulse.Hid;

internal sealed class WindowsHidTransport : IHidTransport
{
    private const uint PresentInterfaces = 0;
    private const int BufferSmall = 0x1a;
    private const uint ReadWriteAccess = 0xc0000000;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const int HidSuccess = 0x00110000;

    public IReadOnlyList<HidCollection> Discover(HidDeviceId deviceId, CancellationToken cancellationToken)
    {
        HidD_GetHidGuid(out var hidGuid);
        string pathPrefix = $"\\\\?\\hid#vid_{deviceId.VendorId:x4}&pid_{deviceId.ProductId:x4}";
        var collections = new List<HidCollection>();
        foreach (string path in GetPresentPaths(hidGuid))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!path.StartsWith(pathPrefix + "&", StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith(pathPrefix + "#", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Access=0 is enough for metadata, including exclusive mouse collections.
            using var handle = Open(path, access: 0);
            var collection = ReadCollection(handle, path);
            if (collection.DeviceId == deviceId)
            {
                collections.Add(collection);
            }
        }

        return collections;
    }

    public IHidFeatureSession OpenFeatureSession(HidCollection collection)
    {
        var handle = Open(collection.Path, ReadWriteAccess);
        try
        {
            if (ReadCollection(handle, collection.Path) != collection)
            {
                throw new IOException("Параметры HID-коллекции изменились после обнаружения.");
            }

            return new FeatureSession(handle, collection.FeatureLength);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static string[] GetPresentPaths(Guid hidGuid)
    {
        // The list can grow between the size query and the read during hot-plug.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int result = CM_Get_Device_Interface_List_SizeW(out uint length, ref hidGuid, null, PresentInterfaces);
            if (result != 0)
            {
                throw new IOException($"Не удалось получить размер списка HID (CONFIGRET 0x{result:X}).");
            }

            var paths = new char[length];
            result = CM_Get_Device_Interface_ListW(ref hidGuid, null, paths, length, PresentInterfaces);
            if (result == 0)
            {
                return new string(paths).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }

            if (result != BufferSmall)
            {
                throw new IOException($"Не удалось получить список HID (CONFIGRET 0x{result:X}).");
            }
        }

        throw new IOException("Список HID менялся во время обнаружения устройств.");
    }

    internal SafeFileHandle OpenOverlappedCollection(HidCollection collection, ushort revision)
    {
        var handle = Open(collection.Path, ReadWriteAccess, flags: 0x40000000);
        try
        {
            if (ReadCollection(handle, collection.Path, out ushort actualRevision) != collection
                || actualRevision != revision)
                throw new IOException("Параметры или USB-ревизия коллекции HID не соответствуют диагностике.");

            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static SafeFileHandle Open(string path, uint access, uint flags = 0)
    {
        var handle = CreateFileW(path, access, ShareReadWrite, IntPtr.Zero, OpenExisting, flags, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        var error = NativeFailure("CreateFileW (HID)");
        handle.Dispose();
        throw error;
    }

    private static HidCollection ReadCollection(SafeFileHandle handle, string path) => ReadCollection(handle, path, out _);

    private static HidCollection ReadCollection(SafeFileHandle handle, string path, out ushort revision)
    {
        var attributes = new HidAttributes { Size = Marshal.SizeOf<HidAttributes>() };
        if (!HidD_GetAttributes(handle, ref attributes))
        {
            throw NativeFailure("HidD_GetAttributes");
        }

        revision = attributes.VersionNumber;

        if (!HidD_GetPreparsedData(handle, out IntPtr data))
        {
            throw NativeFailure("HidD_GetPreparsedData");
        }

        try
        {
            int result = HidP_GetCaps(data, out var caps);
            if (result != HidSuccess)
            {
                throw new IOException($"HidP_GetCaps завершился с кодом 0x{result:X8}.");
            }

            return new HidCollection(path, new HidDeviceId(attributes.VendorId, attributes.ProductId),
                caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength,
                caps.FeatureReportByteLength);
        }
        finally
        {
            HidD_FreePreparsedData(data);
        }
    }

    private static IOException NativeFailure(string operation)
    {
        int code = Marshal.GetLastPInvokeError();
        return new IOException($"{operation} завершился с ошибкой Windows {code}.", new Win32Exception(code));
    }

    private sealed class FeatureSession(SafeFileHandle handle, int featureLength) : IHidFeatureSession
    {
        public void SendFeatureReport(byte[] report)
        {
            if (report.Length != featureLength)
            {
                throw new ArgumentException("Длина отчёта должна совпадать с длиной коллекции HID.", nameof(report));
            }

            if (!HidD_SetFeature(handle, report, (uint)report.Length))
            {
                throw NativeFailure("HidD_SetFeature");
            }
        }

        public byte[] GetFeatureReport(byte reportId)
        {
            var response = new byte[featureLength];
            response[0] = reportId;
            if (!HidD_GetFeature(handle, response, (uint)response.Length))
            {
                throw NativeFailure("HidD_GetFeature");
            }

            return response;
        }

        public void Dispose() => handle.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidAttributes
    {
        public int Size;
        public ushort VendorId;
        public ushort ProductId;
        public ushort VersionNumber;
    }

    // The rest of HIDP_CAPS is reserved words and capability counters.
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct HidCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
    }

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid interfaceClass, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_ListW(ref Guid interfaceClass, string? deviceId, [Out] char[] paths, uint length, uint flags);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetAttributes(SafeFileHandle handle, ref HidAttributes attributes);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidCaps capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_SetFeature(SafeFileHandle handle, [In] byte[] report, uint length);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] report, uint length);
}
