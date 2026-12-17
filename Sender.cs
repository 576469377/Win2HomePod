using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Win2HomePod
{
    internal sealed class Receiver
    {
        public readonly string Name;
        public readonly string Endpoint;
        public Receiver(string name, string endpoint) { Name = name; Endpoint = endpoint; }
        public override string ToString() { return Name + "  ·  " + Endpoint; }

        public static string ParseAddress(string input)
        {
            string[] parts = input.Trim().Split(':');
            if (parts.Length > 2 || !Regex.IsMatch(parts[0], @"^[0-9]{1,3}(\.[0-9]{1,3}){3}$"))
                return null;
            string[] octets = parts[0].Split('.');
            var bytes = new byte[4];
            for (int i = 0; i < bytes.Length; i++)
                if (!byte.TryParse(octets[i], out bytes[i])) return null;
            if (bytes[0] == 0 || bytes[0] >= 224) return null;
            int port = 7000;
            if (parts.Length == 2 && (!int.TryParse(parts[1], NumberStyles.None,
                CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)) return null;
            return new IPAddress(bytes) + ":" + port;
        }

        public static List<Receiver> ParseList(string output)
        {
            var result = new List<Receiver>();
            var endpoints = new HashSet<string>();
            foreach (string line in output.Split('\n'))
            {
                var match = Regex.Match(line, @"^\s*\d+\. '(.*)' at ([0-9.:]+) \(model=");
                if (!match.Success) continue;
                string address = ParseAddress(match.Groups[2].Value);
                if (address != null && !address.StartsWith("127.") && endpoints.Add(address))
                    result.Add(new Receiver(match.Groups[1].Value, address));
            }
            return result;
        }
    }

    internal static class Engine
    {
        private const string Hash = "E5D95A4DF9FB90853614350E07BE2CC958A843E62D494106CBA8BD92287EF468";
        private static readonly string PathToExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "engine", "nyxr.exe");

        public static Process Prepare(string arguments)
        {
            using (var sha = SHA256.Create())
            using (var input = File.OpenRead(PathToExe))
            {
                if (BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "") != Hash)
                    throw new InvalidOperationException("投放引擎校验失败，请重新构建或完整解压程序。");
            }
            var info = new ProcessStartInfo(PathToExe, arguments) {
                UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(PathToExe),
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            info.EnvironmentVariables["RUST_LOG"] = "warn";
            info.EnvironmentVariables["NO_COLOR"] = "1";
            // Keep the engine's device cache separate from other Nyx installations.
            string profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                          "Win2HomePod");
            info.EnvironmentVariables["APPDATA"] = profile;
            return new Process { StartInfo = info };
        }

        public static async Task<List<Receiver>> Discover()
        {
            using (var process = Prepare("discover --timeout 3s"))
            {
                process.Start();
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!await Task.Run(() => process.WaitForExit(9000)))
                {
                    process.Kill();
                    throw new InvalidOperationException("搜索超时，请重试或输入音箱 IP。");
                }
                await errors;
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("搜索失败，请检查局域网连接或手动输入 IP。");
                return Receiver.ParseList(await output);
            }
        }
    }

    internal sealed class Session
    {
        private readonly AudioSource source;
        private readonly string endpoint;
        private readonly string latency;
        private volatile bool stopping;
        private volatile bool lost;
        private volatile bool streaming;
        private volatile string issue;
        private volatile int volume;
        private volatile float level;
        private long packets;
        private long lastReport;
        private readonly Stopwatch elapsed = new Stopwatch();

        public int Volume { set { volume = value; } }
        public float Level { get { return level; } }
        public long Packets { get { return Interlocked.Read(ref packets); } }
        public bool Connected { get { return streaming; } }
        public void Stop() { stopping = true; }

        public Session(AudioSource source, string address, string latency, int volume)
        {
            this.source = source;
            this.volume = volume;
            endpoint = Receiver.ParseAddress(address);
            if (endpoint == null) throw new ArgumentException("无效的音箱地址。");
            if (latency != "balanced" && latency != "stable" && latency != "low")
                throw new ArgumentException("未知延迟模式。");
            this.latency = latency;
        }

        private void OnReport(object sender, DataReceivedEventArgs args)
        {
            string line = args.Data;
            if (string.IsNullOrEmpty(line)) return;
            var match = Regex.Match(line, @"^\{.*?""packets_sent""\s*:\s*(\d+)");
            long count;
            if (match.Success && long.TryParse(match.Groups[1].Value, out count) && count > Packets)
            {
                Interlocked.Exchange(ref packets, count);
                Interlocked.Exchange(ref lastReport, elapsed.ElapsedMilliseconds);
            }
            else if (line.Contains("keep-alive failed")) lost = true;
            else if (Regex.IsMatch(line, "password|pair-setup|unauthorized|authentication|forbidden", RegexOptions.IgnoreCase))
                issue = "配对未通过。请检查「家庭」中的扬声器访问权限和密码要求。";
        }

        private string FailureMessage()
        {
            if (issue != null) return issue;
            return Connected ? "音箱连接中断，请检查网络后重试。" :
                "未能连接。请确认音箱地址、同一局域网和防火墙的入站权限。";
        }

        public Task<string> Run()
        {
            string args = "stream --target " + endpoint +
                " --source stdin --input-live --input-buffer-ms 100 --input-rate 44100" +
                " --input-format s16le --input-channels 2 --audible --volume 25" +
                " --no-remote-control --stats --latency-profile " + latency;
            return RunWith(Engine.Prepare(args));
        }

        internal async Task<string> RunWith(Process process)
        {
            using (var sender = process)
            {
                sender.OutputDataReceived += OnReport;
                sender.ErrorDataReceived += OnReport;
                sender.Start();
                elapsed.Start();
                try
                {
                    sender.BeginOutputReadLine();
                    sender.BeginErrorReadLine();
                    var stream = sender.StandardInput.BaseStream;
                    var pump = Task.Run(() => Pump(stream));
                    while (!pump.IsCompleted && !sender.HasExited && !stopping && !lost)
                    {
                        if (elapsed.ElapsedMilliseconds - Interlocked.Read(ref lastReport) > 18000) break;
                        await Task.Delay(80).ConfigureAwait(false);
                    }
                    bool canceled = stopping;
                    stopping = true;
                    // If stdin is blocked while the receiver goes away, release the writer too.
                    if (await Task.WhenAny(pump, Task.Delay(300)).ConfigureAwait(false) != pump)
                        Kill(sender);
                    try { await pump.ConfigureAwait(false); }
                    catch (IOException) { /* The sender closed its pipe. */ }
                    if (canceled) return null;
                    return FailureMessage();
                }
                finally
                {
                    stopping = true;
                    streaming = false;
                    level = 0;
                    try { sender.StandardInput.Close(); }
                    catch (IOException) { }
                    if (!sender.HasExited) await Task.Run(() => sender.WaitForExit(400)).ConfigureAwait(false);
                    Kill(sender);
                }
            }
        }

        private static void Kill(Process child)
        {
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { }
        }

        private void Pump(Stream input)
        {
            // Nyx emits silence before PCM is provided. Wait for its first successful
            // transport report before touching the default device or capturing audio.
            while (!stopping && Packets == 0) Thread.Sleep(30);
            if (stopping) return;
            var pcm = new short[16384];
            var bytes = new byte[pcm.Length * 2];
            var envelope = new Envelope();
            using (var capture = new Capture(source))
            using (var route = source.SwitchOutput && !stopping ? new OutputRoute(source.Id) : null)
            {
                streaming = true;
                var check = Stopwatch.StartNew();
                var idle = Stopwatch.StartNew();
                while (!stopping)
                {
                    if (check.ElapsedMilliseconds > 1000)
                    {
                        if (route != null && !route.IsCurrent)
                            throw new InvalidOperationException("系统播放设备已更改，连接已断开。");
                        check.Restart();
                    }
                    int frames = capture.Read(pcm);
                    if (frames == 0)
                    {
                        if (idle.ElapsedMilliseconds > 200) level = 0;
                        Thread.Sleep(3);
                        continue;
                    }
                    idle.Restart();
                    level = envelope.Apply(pcm, frames, volume);
                    Buffer.BlockCopy(pcm, 0, bytes, 0, frames * 4);
                    input.Write(bytes, 0, frames * 4);
                }
            }
        }
    }
}
