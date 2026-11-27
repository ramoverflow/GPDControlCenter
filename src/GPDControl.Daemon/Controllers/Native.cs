using System.Runtime.InteropServices;

namespace GPDControl.Daemon.Controllers;

public static class Native
{
    public const int O_RDONLY = 0;
    public const int O_RDWR = 2;
    public const int O_NONBLOCK = 0x800;
    public const int O_CLOEXEC = 0x80000;
    public const int EAGAIN = 11;
    public const int EINTR = 4;
    public const short POLLIN = 0x001;
    public const short POLLOUT = 0x004;
    public const short POLLERR = 0x008;
    public const short POLLHUP = 0x010;

    [StructLayout(LayoutKind.Sequential)]
    public struct PollFd
    {
        public int Fd;
        public short Events;
        public short Revents;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InputId
    {
        public ushort BusType;
        public ushort Vendor;
        public ushort Product;
        public ushort Version;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InputAbsInfo
    {
        public int Value;
        public int Minimum;
        public int Maximum;
        public int Fuzz;
        public int Flat;
        public int Resolution;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InputEvent
    {
        public long Sec;
        public long Usec;
        public ushort Type;
        public ushort Code;
        public int Value;
    }

    [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
    public static extern int open(string path, int flags);

    [DllImport("libc", SetLastError = true)]
    public static extern int close(int fd);

    [DllImport("libc", SetLastError = true)]
    public static extern unsafe nint read(int fd, byte* buf, nint count);

    [DllImport("libc", SetLastError = true)]
    public static extern unsafe nint write(int fd, byte* buf, nint count);

    [DllImport("libc", SetLastError = true)]
    public static extern int poll(PollFd[] fds, nuint nfds, int timeout);

    [DllImport("libc", SetLastError = true)]
    public static extern unsafe int ioctl(int fd, nuint request, void* arg);

    [DllImport("libc", SetLastError = true)]
    public static extern int ioctl(int fd, nuint request, nint arg);

    public static unsafe int Read(int fd, Span<byte> buffer)
    {
        fixed (byte* p = buffer)
            return (int)read(fd, p, buffer.Length);
    }

    public static unsafe int Write(int fd, ReadOnlySpan<byte> buffer)
    {
        fixed (byte* p = buffer)
            return (int)write(fd, p, buffer.Length);
    }

    public static int LastError => Marshal.GetLastWin32Error();

    public static nuint IoctlRead(int type, int nr, int size) => (nuint)(0x80000000u | ((uint)size << 16) | ((uint)type << 8) | (uint)nr);
    public static nuint IoctlWrite(int type, int nr, int size) => (nuint)(0x40000000u | ((uint)size << 16) | ((uint)type << 8) | (uint)nr);
    public static nuint IoctlReadWrite(int type, int nr, int size) => (nuint)(0xC0000000u | ((uint)size << 16) | ((uint)type << 8) | (uint)nr);

    public static readonly nuint EVIOCGRAB = IoctlWrite('E', 0x90, 4);
    public static readonly nuint EVIOCGID = IoctlRead('E', 0x02, 8);
    public static readonly nuint EVIOCGBITKEY = IoctlRead('E', 0x20 + 1, 96);
    public static readonly nuint EVIOCSFF = IoctlWrite('E', 0x80, 48);
    public static readonly nuint EVIOCRMFF = IoctlWrite('E', 0x81, 4);
    public static readonly nuint HIDIOCGFEATURE64 = IoctlReadWrite('H', 0x07, 64);
    public static readonly nuint HIDIOCSFEATURE33 = IoctlReadWrite('H', 0x06, 33);

    public static nuint EVIOCGNAME(int len) => IoctlRead('E', 0x06, len);
    public static nuint EVIOCGABS(int code) => IoctlRead('E', 0x40 + code, 24);
}
