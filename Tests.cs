using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win2HomePod
{
    internal static class Tests
    {
        private static void Check(bool success, string description)
        {
            if (!success) throw new Exception(description);
            Console.WriteLine("PASS  " + description);
        }

        private static void ExpectError(Action action, string description)
        {
            try { action(); }
            catch (InvalidOperationException) { Check(true, description); return; }
            throw new Exception(description);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--sink") return Sink();
            try
            {
                TestParser();
                TestRoute();
                TestDevices();
                TestAudio();
                Task.Run((Func<Task>)TestStream).GetAwaiter().GetResult();
                Render(args.FirstOrDefault());
                Console.WriteLine("All checks passed.");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        private static void TestParser()
        {
            Check(Receiver.ParseAddress(" 192.168.1.28 ") == "192.168.1.28:7000" &&
                  Receiver.ParseAddress("10.0.0.2:9000") == "10.0.0.2:9000", "manual IP and port");
            string[] bad = { "10.0.0.256", "0.0.0.0", "224.0.0.1", "1.2.3.4:0", "1.2.3.4:65536",
                "1.2.3.4 --volume 100", "::1", "1.2.3", "music", "1.2.3.4:7:1" };
            Check(bad.All(x => Receiver.ParseAddress(x) == null), "invalid targets and command arguments rejected");
            var found = Receiver.ParseList("Discovered 2 AirPlay / RAOP device(s):\r\n" +
                "1. '客厅' at 192.168.1.20:7000 (model=AudioAccessory, et=, cn=)\r\n" +
                "2. 'Duplicate' at 192.168.1.20:7000 (model=Other, et=, cn=)\n");
            Check(found.Count == 1 && found[0].Name == "客厅", "UTF-8 discovery and deduplication");
        }

        private static void TestDevices()
        {
            var empty = AudioSource.List(add => add("physical", "Speakers", 0));
            Check(empty[0].Id == "" && !empty.Any(d => d.SwitchOutput), "mirror without a driver");
            var native = AudioSource.List(add => add("driver", "自定义名称", 1));
            Check(native[0].Id == "driver" && native[0].SwitchOutput && native[0].IsVirtualSpeaker,
                  "native device without VB-CABLE, identified after rename");
            Check(native.Count(d => d.Id == "driver" && !d.SwitchOutput) == 1,
                  "explicit virtual device selection preserves Windows route");
            foreach (bool reverse in new[] { true, false })
            {
                var devices = AudioSource.List(add => {
                    if (reverse) add("driver", "Speakers", 1);
                    add("vb", "CABLE Input (VB-Audio Virtual Cable)", 0);
                    if (!reverse) add("driver", "Speakers", 1);
                });
                Check(devices[0].Id == "driver" && devices[1].Id == "vb" && devices[1].SwitchOutput,
                      "native first with both drivers, reverse=" + reverse);
            }
            var existing = AudioSource.List(add => add("legacy", "CABLE Input (VB-Audio Virtual Cable)", 0));
            Check(existing[0].Id == "legacy" && existing[0].SwitchOutput, "legacy route compatibility");
            var similar = AudioSource.List(add => add("physical", "Win2HomePod", 0));
            Check(!similar.Any(d => d.SwitchOutput || d.IsVirtualSpeaker), "display name alone cannot trigger a switch");
        }

        private static void TestRoute()
        {
            // Simulate endpoint changes in memory. Never call the real SetOutput.
            var routes = new[] { "headphones", "mixer", "chat" };
            Func<int,string> get = i => routes[i];
            Action<int,string> set = (i,id) => routes[i] = id;
            using (var r = new OutputRoute("cable", get, set))
                Check(r.IsCurrent && routes[2] == "chat", "switch playback roles, leave communications alone");
            Check(routes.SequenceEqual(new[]{"headphones","mixer","chat"}), "restore previous defaults");
            using (var r = new OutputRoute("cable", get, set)) routes[0] = "usb";
            Check(routes[0] == "usb" && routes[1] == "mixer", "keep later user selection");
            ExpectError(() => new OutputRoute("cable", get, (i,id) => {
                if (i == 1) throw new InvalidOperationException();
                set(i, id);
            }), "partial switch failure");
            Check(routes[0] == "usb" && routes[1] == "mixer", "rollback after partial failure");
        }

        private static void TestAudio()
        {
            var env = new Envelope();
            var audio = Enumerable.Repeat((short)12000, 88200).ToArray();
            env.Apply(audio, 44100, 50);
            Check(audio[0] == 0 && audio.Last() == 3000 && audio[44100] == 1500, "one second fade and gain");
            env.Apply(audio, 44100, 0);
            Check(audio.All(s => s == 0), "immediate digital mute");
            audio = Enumerable.Repeat((short)3000, 88200).ToArray();
            env.Apply(audio, 44100, 100);
            audio[0] = short.MinValue;
            audio[1] = short.MaxValue;
            env.Apply(audio, 1, 100);
            Check(audio[0] >= -22938 && audio[1] <= 22938 && audio[0] < 0, "stereo peak limit");
            ExpectError(() => new Envelope().Apply(Enumerable.Repeat(short.MinValue, 17640).ToArray(),
                8820, 100), "sustained excessive signal aborts");
        }

        private static int Sink()
        {
            // A private pipe, no playback, recording or network access.
            try
            {
                Console.WriteLine("{\"packets_sent\":12}");
                Console.Out.Flush();
                var data = new byte[4096];
                using (var pipe = Console.OpenStandardInput())
                {
                    int count = 12;
                    while (pipe.Read(data, 0, data.Length) > 0)
                    {
                        Console.WriteLine("{\"packets_sent\":" + (++count) + "}");
                        Console.Out.Flush();
                    }
                }
            }
            catch (IOException) { }
            return 0;
        }

        private static async Task TestStream()
        {
            var sources = AudioSource.List();
            Check(!sources[0].IsMusic && sources.Any(s => s.Id == ""), "system audio is primary");
            var defaults = new[] { OutputRoute.DefaultOutput(0), OutputRoute.DefaultOutput(1) };
            Check(defaults.All(id => sources.Any(x => x.Id == id)), "read active playback roles");
            var system = sources.First(x => x.Id == "");
            foreach (var item in sources.Where(x => x == system || x.SwitchOutput))
            {
                using (var capture = new Capture(item))
                    Check(capture.Read(new short[16384]) >= 0, "open WASAPI " + (item.SwitchOutput ? "VB-CABLE" : "default"));
            }
            using (var child = Engine.Prepare("--version"))
            {
                child.Start();
                var version = child.StandardOutput.ReadToEnd();
                Check(child.WaitForExit(3000) && child.ExitCode == 0 && version.Contains("0.9.5"), "pinned Nyx version");
            }
            var receivers = await Engine.Discover();
            Console.WriteLine("PASS  AirPlay discovery, receivers: " + receivers.Count);
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            try
            {
                string address = server.LocalEndpoint.ToString();
                var connect = server.AcceptTcpClientAsync();
                var trial = new Session(sources[0], address, "balanced", 0);
                var pending = trial.Run();
                var first = await Task.WhenAny(connect, pending, Task.Delay(6000));
                Check(first == connect && !trial.Connected, "real AirPlay client reached local test listener");
                using (var peer = await connect)
                {
                    trial.Stop();
                    Check(await Task.WhenAny(pending, Task.Delay(3000)) == pending && await pending == null,
                          "cancel a stalled handshake");
                }
                var failed = new Session(sources[0], address, "low", 0);
                var failure = failed.Run();
                using (var peer = await server.AcceptTcpClientAsync().WithDeadline()) { }
                Check(await Task.WhenAny(failure, Task.Delay(7000)) == failure && await failure != null &&
                      !failed.Connected, "failed pairing reported");
            }
            finally { server.Stop(); }
            var fake = new Process {
                StartInfo = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--sink") {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
                }
            };
            var stream = new Session(system, "127.0.0.1", "stable", 0);
            var sending = stream.RunWith(fake);
            try
            {
                for (int i = 0; i < 60 && !sending.IsCompleted && stream.Packets <= 12; ++i) await Task.Delay(50);
                Check(stream.Connected && stream.Packets >= 12 && stream.Level == 0, "muted local capture and telemetry");
                Console.WriteLine("Local PCM read reports (can be zero if device is idle): " + (stream.Packets-12));
            }
            finally
            {
                stream.Stop();
                Check(await Task.WhenAny(sending, Task.Delay(3000)) == sending && await sending == null && !stream.Connected,
                      "stop stream and release pipe");
            }
            Check(defaults[0] == OutputRoute.DefaultOutput(0) && defaults[1] == OutputRoute.DefaultOutput(1),
                  "actual playback roles unchanged");
        }

        private static async Task<T> WithDeadline<T>(this Task<T> task)
        {
            if (await Task.WhenAny(task, Task.Delay(6000)) != task) throw new TimeoutException();
            return await task;
        }

        private static void Render(string preview)
        {
            var controller = new App();
            var window = controller.View;
            var source = (ComboBox)window.FindName("Source");
            source.ItemsSource = AudioSource.List(add => add("driver", "扬声器 (Win2HomePod)", 1));
            source.SelectedIndex = 0;
            var hint = (TextBlock)window.FindName("RouteHint");
            Check(hint.Text.Contains("Win2HomePod") && !hint.Text.Contains("CABLE") &&
                  ((Button)window.FindName("Action")).Content.ToString() == "连接并切换输出",
                  "virtual speaker UI without VB-CABLE");
            source.SelectedIndex = 2;
            Check(hint.Text.Contains("音量合成器") &&
                  ((Button)window.FindName("Action")).Content.ToString() == "连接音箱",
                  "app-specific route UI");
            source.SelectedIndex = 0;
            var content = (FrameworkElement)window.Content;
            var size = new Size(790,516);
            content.Measure(size);
            content.Arrange(new Rect(size));
            content.UpdateLayout();
            var shot = new RenderTargetBitmap(790,516,96,96,PixelFormats.Pbgra32);
            shot.Render(content);
            var button = (Button)window.FindName("Action");
            var pos = button.TranslatePoint(new Point(0,button.ActualHeight), content);
            Check(pos.Y < size.Height && button.ActualHeight > 40, "WPF layout and main action");
            if (!string.IsNullOrEmpty(preview))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(shot));
                using (var output = File.Create(preview)) encoder.Save(output);
            }
            ((Button)window.FindName("Mute")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((TextBlock)window.FindName("VolumeLabel")).Text == "0%", "mute button");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((TextBlock)window.FindName("Status")).Text == "请选择音箱", "no implicit connection");
            var speaker = (ComboBox)window.FindName("Speaker");
            speaker.Items.Add(new Receiver("Bedroom", "192.168.1.22:7000"));
            speaker.SelectedIndex = 0;
            Check(controller.Address() == "192.168.1.22:7000", "select a discovered receiver");
            speaker.Text = "10.0.0.3";
            Check(controller.Address() == "10.0.0.3:7000", "manual address takes precedence");
            window.Close();
        }
    }
}
