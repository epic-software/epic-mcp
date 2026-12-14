using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Epic.Infra.Git;

/// <summary>
/// Compares open directories on the same host without guessing the volume's path comparison rules.
/// </summary>
internal readonly partial record struct DirectoryIdentity(ulong Volume, UInt128 File)
{
    /// <summary>
    /// Captures the volume and file identifier of an existing directory.
    /// </summary>
    internal static DirectoryIdentity Read(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            using SafeFileHandle handle = OpenWindows(path, 0x80, 7, 0, 3, 0x02200000, 0);
            if (handle.IsInvalid || !ReadWindowsAttributes(handle, 9, out WindowsAttributes attributes, 8)
                || ((FileAttributes)attributes._flags & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory
                || !ReadWindowsIdentity(handle, 18, out WindowsFileId id, 24)
                || (id._low | id._high) == 0)
            {
                throw Unavailable();
            }

            return new(id._volume, new UInt128(id._high, id._low));
        }

        if (OperatingSystem.IsMacOS())
        {
            // O_CLOEXEC | O_DIRECTORY | O_NOFOLLOW on Darwin.
            using SafeFileHandle handle = OpenUnixDirectory(path, 0x01100100);
            var request = new MacAttributeList { _bitmapCount = 5, _common = 0x02000002 };
            if (ReadMacIdentity(handle, ref request, out MacFileId id, 16, 0) != 0 || id._length != 16 || id._file == 0)
            {
                throw Unavailable();
            }

            return new(id._device, id._file);
        }

        if (OperatingSystem.IsLinux())
        {
            const int closeOnExec = 0x80000;
            int directoryNoFollow = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X86 or Architecture.X64 => 0x30000,
                Architecture.Arm or Architecture.Arm64 => 0xC000,
                _ => throw new PlatformNotSupportedException("The Linux host does not provide a supported directory identity.")
            };
            using SafeFileHandle handle = OpenUnixDirectory(path, closeOnExec | directoryNoFollow);
            if (ReadLinuxIdentity(handle, string.Empty, 0x1000, 0x100, out LinuxFileId id) != 0
                || (id._mask & 0x100) == 0 || id._file == 0)
            {
                throw Unavailable();
            }

            return new(((ulong)id._deviceMajor << 32) | id._deviceMinor, id._file);
        }

        throw new PlatformNotSupportedException("The host does not provide a supported directory identity.");
    }

    private static SafeFileHandle OpenUnixDirectory(string path, int flags)
    {
        int descriptor = OpenUnix(path, flags);
        if (descriptor < 0)
        {
            throw Unavailable();
        }

        return new SafeFileHandle(descriptor, ownsHandle: true);
    }

    private static IOException Unavailable() =>
        new("The directory identity could not be established.", new Win32Exception(Marshal.GetLastPInvokeError()));

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle OpenWindows(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadWindowsAttributes(SafeFileHandle handle, int informationClass, out WindowsAttributes result, uint length);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadWindowsIdentity(SafeFileHandle handle, int informationClass, out WindowsFileId result, uint length);

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int OpenUnix(string path, int flags);

    [LibraryImport("libc", EntryPoint = "fgetattrlist", SetLastError = true)]
    private static partial int ReadMacIdentity(SafeFileHandle handle, ref MacAttributeList request, out MacFileId result, nuint length, nuint options);

    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int ReadLinuxIdentity(SafeFileHandle handle, string path, int flags, uint mask, out LinuxFileId result);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowsAttributes
    {
        internal uint _flags;
        internal uint _reparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowsFileId
    {
        internal ulong _volume;
        internal ulong _low;
        internal ulong _high;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MacAttributeList
    {
        internal ushort _bitmapCount;
        internal ushort _reserved;
        internal uint _common;
        internal uint _volume;
        internal uint _directory;
        internal uint _file;
        internal uint _fork;
    }

    // Darwin packs returned attributes on four-byte boundaries.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct MacFileId
    {
        internal uint _length;
        internal uint _device;
        internal ulong _file;
    }

    // statx has the same buffer layout on Linux x64 and arm64.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxFileId
    {
        [FieldOffset(0)] internal uint _mask;
        [FieldOffset(32)] internal ulong _file;
        [FieldOffset(136)] internal uint _deviceMajor;
        [FieldOffset(140)] internal uint _deviceMinor;
    }
}
