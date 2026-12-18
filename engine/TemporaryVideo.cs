using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static class TemporaryVideo
{
    private const int BufferSize = 65536;
    private const uint GenericReadWrite = 0xC0000000;
    private const uint CreateNew = 1;
    private const uint FileAttributeTemporary = 0x00000100;
    private const uint FileFlagDeleteOnClose = 0x04000000;
    private const uint FileFlagSequentialScan = 0x08000000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share,
        nint security, uint disposition, uint flags, nint template);

    internal static FileStream Open(string path, bool preferCache)
    {
        if (!preferCache)
            return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                BufferSize, FileOptions.SequentialScan | FileOptions.DeleteOnClose);

        // Windows may keep temporary data in cache while sufficient memory is available.
        SafeFileHandle handle = CreateFileW(Path.GetFullPath(path), GenericReadWrite, 0, 0, CreateNew,
            FileAttributeTemporary | FileFlagDeleteOnClose | FileFlagSequentialScan, 0);
        try
        {
            if (handle.IsInvalid)
            {
                var error = new Win32Exception(Marshal.GetLastPInvokeError());
                throw new IOException(error.Message, error);
            }
            return new FileStream(handle, FileAccess.ReadWrite, BufferSize, isAsync: false);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }
}
