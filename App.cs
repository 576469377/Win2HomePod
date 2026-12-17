using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("Win2HomePod")]
[assembly: AssemblyVersion("0.2.0.0")]

namespace Win2HomePod
{
    internal sealed class App
    {
        [STAThread]
        public static void Main()
        {
            bool first;
            using (var single = new Mutex(true, @"Local\Win2HomePod.Main", out first))
            {
                if (!first)
                {
                    MessageBox.Show("程序已在运行，请在任务栏通知区域双击 Win2HomePod。", "Win2HomePod");
                    return;
                }
                var application = new Application();
                try
                {
                    var controller = new App();
                    controller.InitTray();
                    controller.window.Loaded += (s,e) => controller.Search();
                    application.Run(controller.window);
                }
                catch (Exception e)
                {
                    MessageBox.Show("程序未能启动，请检查解压目录是否完整。\n" + e.GetBaseException().Message,
                                    "Win2HomePod", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private readonly Window window;
        private readonly ComboBox speaker, source, latency;
        private readonly Slider volume;
        private readonly Button action, refresh, mute;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        private Session session;
        private Forms.NotifyIcon tray;
        private bool closing, canceling, muted;
        private bool searching;
        private bool announced;
        private const string Ready = "等待连接";
        private const string Blue = "#3458DE";
        private const string Red = "#BE3A52";
        private const string Grey = "#8799BE";

        private T Find<T>(string name) where T : class { return (T)window.FindName(name); }
        private static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

        internal App()
        {
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                window = (Window)XamlReader.Load(xaml);
            speaker = Find<ComboBox>("Speaker");
            source = Find<ComboBox>("Source");
            latency = Find<ComboBox>("Latency");
            volume = Find<Slider>("Volume");
            action = Find<Button>("Action");
            refresh = Find<Button>("Refresh");
            mute = Find<Button>("Mute");
            action.Click += (s,e) => Toggle();
            refresh.Click += (s,e) => Search();
            volume.ValueChanged += (s,e) => { muted = false; AdjustVolume(); };
            mute.Click += (s,e) => { muted = !muted; AdjustVolume(); };
            source.SelectionChanged += (s,e) => UpdateSource();
            LoadSources();
            AdjustVolume();
            timer.Tick += (s,e) => ShowStats();
            window.Closing += (s,e) => {
                if (session == null) return;
                e.Cancel = true;
                closing = true;
                Stop();
            };
            window.PreviewKeyDown += (s,e) => {
                if (e.Key == Key.Escape && session != null) { Stop(); e.Handled = true; }
            };
        }

        internal Window View { get { return window; } }

        private void InitTray()
        {
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示 Win2HomePod", null, (s, e) => Restore());
            var stop = menu.Items.Add("断开连接", null, (s, e) => Stop());
            menu.Opening += (s,e) => stop.Enabled = session != null && !canceling;
            menu.Items.Add("退出", null, (s,e) => window.Close());
            tray = new Forms.NotifyIcon {
                Text = "Win2HomePod",
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),
                ContextMenuStrip = menu,
                Visible = true
            };
            tray.DoubleClick += (s,e) => Restore();
            window.StateChanged += (s,e) => {
                if (window.WindowState == WindowState.Minimized) window.Hide();
            };
            window.Closed += (s,e) => { tray.Visible = false; tray.Dispose(); menu.Dispose(); };
        }

        private void Restore()
        {
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
        }

        private void Status(string title, string detail, string color)
        {
            Find<TextBlock>("Status").Text = title;
            Find<TextBlock>("Detail").Text = detail;
            Find<System.Windows.Shapes.Ellipse>("Dot").Fill = Color(color);
            if (tray != null) tray.Text = "Win2HomePod  ·  " + title;
        }

        private void LoadSources()
        {
            var old = source.SelectedItem as AudioSource;
            var items = AudioSource.List();
            source.ItemsSource = items;
            source.SelectedItem = old == null ? items.First() :
                (items.FirstOrDefault(x => x.Id == old.Id && x.SwitchOutput == old.SwitchOutput)
                 ?? items.First(x => x.Id == ""));
        }

        private void UpdateSource()
        {
            var item = source.SelectedItem as AudioSource;
            if (item == null) return;
            Find<TextBlock>("RouteHint").Text = item.IsVirtualSpeaker
                ? (item.SwitchOutput
                    ? "连接后，跟随系统默认输出的应用将切到 Win2HomePod。断开时自动恢复原播放设备。"
                    : "仅投放发往 Win2HomePod 的声音。可在 Windows 音量合成器中将指定应用的输出设为 Win2HomePod。")
                : item.SwitchOutput
                ? "将默认声音切到 CABLE Input，断开后恢复。应用需跟随系统输出，请先确认 CABLE Output 未用作通话麦克风。"
                : item.IsMusic ? "只投放 QQ 音乐进程的声音。本地仍然播放，需先打开播放器。"
                : "将所选设备的声音同步到音箱，本地仍然播放。系统默认输出在连接时确定。";
            if (session == null) action.Content = item.SwitchOutput ? "连接并切换输出" : "连接音箱";
        }

        private async void Search()
        {
            if (searching || session != null) return;
            searching = true;
            refresh.IsEnabled = false;
            refresh.Content = "搜索中…";
            Status(Ready, "正在搜索局域网内的音箱…", Grey);
            try
            {
                LoadSources();
                var devices = await Engine.Discover();
                if (session != null || closing) return;
                string current = Address();
                string text = speaker.Text;
                speaker.ItemsSource = devices;
                var match = devices.FirstOrDefault(x => x.Endpoint == current);
                if (match != null) speaker.SelectedItem = match;
                else if (!string.IsNullOrWhiteSpace(text)) speaker.Text = current ?? text;
                else if (devices.Count > 0) speaker.SelectedIndex = 0;
                Status(Ready, devices.Count > 0 ? "已找到 " + devices.Count + " 台音箱，请确认目标设备。" :
                    "没有找到音箱。请检查局域网连接，或手动输入音箱的 IP 地址。", Grey);
            }
            catch (Exception e)
            {
                if (session == null && !closing)
                    Status("搜索失败", Message(e), Red);
            }
            finally
            {
                searching = false;
                refresh.IsEnabled = session == null;
                refresh.Content = "重新搜索";
            }
        }

        internal string Address()
        {
            var selected = speaker.SelectedItem as Receiver;
            if (selected != null && selected.ToString() == speaker.Text) return selected.Endpoint;
            return Receiver.ParseAddress(speaker.Text);
        }

        private int Volume { get { return muted ? 0 : (int)volume.Value; } }
        private void AdjustVolume()
        {
            Find<TextBlock>("VolumeLabel").Text = Volume + "%";
            mute.Content = muted ? "取消静音" : "静音";
            if (session != null) session.Volume = Volume;
        }

        private static string Message(Exception e)
        {
            if (e is InvalidOperationException) return e.Message;
            if (e is COMException) return "无法使用所选播放设备，请检查共享模式或重新选择设备。错误码 " + e.HResult.ToString("X8");
            return "请检查程序文件是否完整，并重试。错误码 " + e.HResult.ToString("X8");
        }

        private async void Toggle()
        {
            if (session != null) { Stop(); return; }
            string address = Address();
            if (address == null)
            {
                Status("请选择音箱", "请选择已发现的设备，或输入 IPv4 地址，例如 192.168.1.20。", Grey);
                speaker.Focus();
                return;
            }
            string problem = null;
            announced = canceling = false;
            try
            {
                session = new Session((AudioSource)source.SelectedItem, address,
                    (string)((ComboBoxItem)latency.SelectedItem).Tag, Volume);
                speaker.IsEnabled = source.IsEnabled = latency.IsEnabled = refresh.IsEnabled = false;
                action.Content = "取消连接";
                action.Background = Color(Red);
                Status("正在连接", "正在与音箱建立连接，请稍候…", Blue);
                timer.Start();
                problem = await session.Run();
            }
            catch (Exception e) { problem = Message(e); }
            finally
            {
                timer.Stop();
                session = null;
                speaker.IsEnabled = source.IsEnabled = latency.IsEnabled = action.IsEnabled = true;
                refresh.IsEnabled = !searching;
                action.Background = Color(Blue);
                UpdateSource();
                Find<Border>("Meter").Width = 0;
                if (problem == null) Status("已断开", "已停止投放。", Grey);
                else
                {
                    Status("连接已停止", problem, Red);
                    if (tray != null && !window.IsVisible)
                        tray.ShowBalloonTip(5000, "Win2HomePod", problem, Forms.ToolTipIcon.Warning);
                }
                if (closing)
                {
                    if (problem != null) MessageBox.Show(problem, "Win2HomePod");
                    window.Close();
                }
            }
        }

        private void ShowStats()
        {
            if (session == null || canceling || !session.Connected) return;
            if (!announced)
            {
                announced = true;
                action.Content = "断开连接";
                Status("已连接", "", "#14836C");
            }
            Find<TextBlock>("Detail").Text = (Volume == 0 ? "已静音" : "发送中") +
                "  ·  " + session.Packets.ToString("N0") + " 个音频包";
            var bar = Find<Border>("Meter");
            bar.Width = Math.Max(bar.Width * .80, 255 * Math.Sqrt(session.Level));
        }

        private void Stop()
        {
            if (session == null || canceling) return;
            canceling = true;
            action.IsEnabled = false;
            action.Content = "正在断开…";
            session.Stop();
        }
    }
}
