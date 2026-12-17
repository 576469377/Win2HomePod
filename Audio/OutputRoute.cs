using System;
using System.Runtime.InteropServices;

namespace Win2HomePod
{
    // Take ownership of the two playback roles only while a connection exists.
    internal sealed class OutputRoute : IDisposable
    {
        [DllImport("Loopback.dll", CallingConvention = CallingConvention.Cdecl, PreserveSig = false)]
        [return: MarshalAs(UnmanagedType.LPWStr)]
        internal static extern string DefaultOutput(int role);

        [DllImport("Loopback.dll", CallingConvention = CallingConvention.Cdecl, PreserveSig = false,
                   CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern void SetOutput(int role, string id);

        private readonly string target;
        private readonly string[] original;
        private readonly Func<int, string> read;
        private readonly Action<int, string> write;
        private bool active;

        public OutputRoute(string id) : this(id, DefaultOutput, SetOutput) { }

        internal OutputRoute(string id, Func<int, string> read, Action<int, string> write)
        {
            this.read = read;
            this.write = write;
            target = id;
            original = new[] { read(0), read(1) };
            active = true;
            try
            {
                for (int role = 0; role < original.Length; ++role)
                    if (read(role) != target) write(role, target);
                if (!IsCurrent) throw new InvalidOperationException();
            }
            catch (Exception e)
            {
                Dispose();
                throw new InvalidOperationException("无法切换默认播放设备，请改用同步播放。", e);
            }
        }

        public bool IsCurrent { get { return read(0) == target && read(1) == target; } }

        public void Dispose()
        {
            if (!active) return;
            active = false;
            bool failed = false;
            for (int role = 0; role < original.Length; ++role)
            {
                try
                {
                    // Never overwrite a later selection made in Windows.
                    if (original[role] != target && read(role) == target)
                    {
                        write(role, original[role]);
                        if (read(role) != original[role]) failed = true;
                    }
                }
                catch (Exception) { failed = true; }
            }
            if (failed)
                throw new InvalidOperationException("无法恢复原设备，请在 Windows 声音设置中选择播放设备。");
        }
    }
}
