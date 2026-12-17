using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace Win2HomePod
{
    internal sealed class AudioSource
    {
        public string Name { get; private set; }
        public string Id { get; private set; }
        public bool IsMusic { get { return Id == "qqmusic"; } }
        public bool SwitchOutput { get; private set; }
        public bool IsVirtualSpeaker { get; private set; }
        public override string ToString() { return Name; }

        public static List<AudioSource> List()
        {
            return List(Capture.ListPlaybackDevices);
        }

        internal static List<AudioSource> List(Action<Capture.AddDevice> enumerate)
        {
            var items = new List<AudioSource>
            {
                new AudioSource { Name = "同步播放  ·  系统默认输出", Id = "" }
            };
            AudioSource speaker = null, cable = null;
            enumerate((id, name, isHomePod) => {
                if (isHomePod != 0)
                {
                    speaker = speaker ?? new AudioSource {
                        Name = "切换系统输出  ·  Win2HomePod", Id = id, SwitchOutput = true, IsVirtualSpeaker = true
                    };
                    items.Add(new AudioSource { Name = "仅此设备  ·  " + name, Id = id, IsVirtualSpeaker = true });
                    return;
                }
                if (name.Equals("CABLE Input (VB-Audio Virtual Cable)", StringComparison.OrdinalIgnoreCase))
                    cable = new AudioSource { Name = "切换系统输出  ·  VB-CABLE", Id = id, SwitchOutput = true };
                items.Add(new AudioSource { Name = name, Id = id });
            });
            if (cable != null) items.Insert(0, cable);
            if (speaker != null) items.Insert(0, speaker);
            items.Add(new AudioSource { Name = "仅 QQ 音乐  ·  测试", Id = "qqmusic" });
            return items;
        }

        public static Process FindPlayer()
        {
            var players = Process.GetProcessesByName("QQMusic");
            Process selected = null;
            try
            {
                // Prefer the process that owns the player UI, including when minimized to the tray.
                return selected = players.OrderByDescending(p => p.MainWindowHandle != IntPtr.Zero)
                              .ThenBy(p => p.StartTime).FirstOrDefault();
            }
            catch (InvalidOperationException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
            finally { foreach (var p in players) if (p != selected) p.Dispose(); }
        }
    }

    internal sealed class Capture : IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        internal delegate void AddDevice(string id, string name, int isHomePod);

        [DllImport("Loopback.dll", CallingConvention = CallingConvention.Cdecl, PreserveSig = false)]
        internal static extern void ListPlaybackDevices(AddDevice callback);

        [DllImport("Loopback.dll", CallingConvention = CallingConvention.Cdecl,
            CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        private static extern IntPtr OpenCapture(int pid, string id);

        [DllImport("Loopback.dll", CallingConvention = CallingConvention.Cdecl, PreserveSig = false)]
        private static extern int ReadCapture(IntPtr handle, [Out] short[] buffer, int capacityFrames);

        [DllImport("Loopback.dll", CallingConvention = CallingConvention.Cdecl, PreserveSig = false)]
        private static extern void CloseCapture(IntPtr handle);

        private IntPtr handle;
        private readonly Process player;

        public Capture(AudioSource source)
        {
            if (source.IsMusic)
            {
                player = AudioSource.FindPlayer();
                if (player == null)
                    throw new InvalidOperationException("请先打开 QQ 音乐，或选择其他音源。");
            }
            try { handle = OpenCapture(player == null ? 0 : player.Id, source.Id); }
            catch
            {
                if (player != null) player.Dispose();
                throw;
            }
        }

        public int Read(short[] data)
        {
            if (player != null && player.HasExited)
                throw new InvalidOperationException("QQ 音乐已退出，投放已停止。");
            return ReadCapture(handle, data, data.Length / 2);
        }

        public void Dispose()
        {
            if (handle == IntPtr.Zero) return;
            CloseCapture(handle);
            handle = IntPtr.Zero;
            if (player != null) player.Dispose();
        }
    }

    // One instance per session. Volumes affect the network copy only.
    internal sealed class Envelope
    {
        private double gain;
        private int startupFrames;
        private int loudFrames;
        private double blockEnergy;
        private int blockFrames;
        private const int FramesPerBlock = 441;

        public float Apply(short[] samples, int frames, int percent)
        {
            double target = Math.Pow(Math.Max(0, Math.Min(100, percent)) / 100.0, 2);
            if (target == 0) gain = 0;
            int peak = 0;
            for (int i = 0; i < frames * 2; i += 2)
            {
                int left = samples[i], right = samples[i + 1];
                double amplitude = Math.Max(Math.Abs(left), Math.Abs(right)) / 32768.0;
                blockEnergy += amplitude * amplitude;
                if (++blockFrames == FramesPerBlock)
                {
                    // Latch on sustained, unusually high input. Do not resume automatically.
                    loudFrames = blockEnergy > 0.36 * FramesPerBlock ? loudFrames + FramesPerBlock : 0;
                    blockFrames = 0;
                    blockEnergy = 0;
                    if (loudFrames >= 20 * FramesPerBlock)
                        throw new InvalidOperationException("输入持续过强，已停止投放。请先调低音源音量。");
                }
                if (startupFrames < 44100) startupFrames++;
                double requested = target * startupFrames / 44100;
                gain += Math.Max(-1.0 / 441, Math.Min(1.0 / 8820, requested - gain));
                double safeGain = Math.Min(gain, 0.70 / Math.Max(amplitude, 0.0001));
                samples[i] = (short)(left * safeGain);
                samples[i + 1] = (short)(right * safeGain);
                peak = Math.Max(peak, (int)(amplitude * safeGain * 32768));
            }
            return peak / 32768f;
        }
    }
}
