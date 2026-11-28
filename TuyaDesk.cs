using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using Data = System.Collections.Generic.Dictionary<string, object>;

// The in-box compiler otherwise applies legacy .NET Framework TLS defaults.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.2")]

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if(args.Contains("--smoke-test")){
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);AppStorage.Migrate();
            if(AppFeatures.Current.Inverter||AppFeatures.Current.Bms||AppFeatures.Current.TuyaPolling||AppFeatures.Current.Solar)return 91;
            using(var form=new Dashboard(false))using(var clock=new Timer {Interval=15000}){clock.Tick+=delegate {clock.Stop();form.Dispose();Application.ExitThread();};clock.Start();Application.Run(form);}Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-results"));File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-results","smoke.txt"),"PASS: clean startup, 15-second UI loop, orderly dispose. WorkingSetBytes="+System.Diagnostics.Process.GetCurrentProcess().WorkingSet64);return 0;
        }
        if(args.Length==2&&args[0]=="--battery-layout-preview"){AutonomySettings.Load().Edit(null,delegate {},args[1]);return 0;}
        if(args.Length==2&&args[0]=="--features-layout-preview"){AppFeatures.Edit(null,args[1]);return 0;}
        if(args.Length==2&&args[0]=="--connection-layout-preview")return InverterLocalView.RenderConnectionPreview(args[1]);
        if(args.Length==2&&args[0]=="--colors-layout-preview")return InverterNotifications.RenderColorsPreview(args[1]);
        if(args.Length==2&&args[0]=="--fields-layout-preview")return TaskbarMeters.RenderFieldsPreview(args[1]);
        if(args.Length==2&&args[0]=="--toast-layout-preview")return InverterToast.RenderPreview(args[1]);
        if(args.Length==2&&args[0]=="--forecast-layout-preview")return ForecastPanel.RenderPreview(args[1]);
        if (args.Contains("--refresh-self-test")){AppFeatures.Current.Inverter=true;return FullRefreshRequest.SelfTest()+InverterLocalView.RefreshControlSelfTest();}
        if (args.Contains("--jbd-self-test")) return JbdBleClient.SelfTest();
        if(args.Contains("--embedding-self-test"))return TaskbarMeters.EmbeddingSelfTest();
        if (args.Contains("--settings-self-test")) return SettingsWindow.SelfTest()+InverterLocalView.LayoutSelfTest()+TaskbarMeters.LabelsSelfTest();
        if (args.Contains("--balance-self-test")) return InverterBalance.SelfTest();
        if (args.Contains("--diagnostics-self-test")) return ConnectionDiagnostics.SelfTest();
        if (args.Contains("--autonomy-self-test")) return AutonomyForecast.SelfTest();
        if (args.Contains("--notifications-self-test")) return InverterAlertPolicy.SelfTest();
        if (args.Length == 2 && args[0] == "--import-inverter-config")
        {
            new JavaScriptSerializer().Deserialize<InverterConnection>(File.ReadAllText(args[1])).Save();
            return 0;
        }
        if (args.Length == 2 && args[0] == "--inverter-self-test") return InverterLocalView.SelfTest(args[1]);
        if (args.Length == 2 && args[0] == "--inverter-probe") return InverterLocalView.Probe(args[1]);
        if (args.Length == 2 && args[0] == "--inverter-stability") return InverterLocalView.Probe(args[1], true);
        if (args.Length == 2 && args[0] == "--inverter-fast-probe") return InverterLocalView.Probe(args[1], false, true);
        if(args.Contains("--hardware-self-test"))return HardwareOptions.SelfTest();
        if (args.Contains("--self-test")) return SelfTest();
        bool firstInstance;
        using (var reopen = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, @"Local\TuyaDesk.Public.Reopen"))
        using (var instance = new System.Threading.Mutex(true, @"Local\TuyaDesk.Public.Instance", out firstInstance))
        {
            if (!firstInstance)
            {
                if (!args.Contains("--tray")) reopen.Set();
                return 0;
            }
            try { RunDashboard(args.Contains("--tray"), reopen); }
            finally { instance.ReleaseMutex(); }
        }
        return 0;
    }

    private static void RunDashboard(bool startInTray, System.Threading.EventWaitHandle reopen)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try{AppStorage.Migrate();}catch(Exception e){MessageBox.Show("Не удалось перенести данные: "+e.Message,"Tuya Desk");return;}
        using (var dashboard = new Dashboard(startInTray))
        {
            var handle = dashboard.Handle;
            var wait = System.Threading.ThreadPool.RegisterWaitForSingleObject(reopen, delegate
            {
                try { dashboard.BeginInvoke((Action)dashboard.RestoreFromTray); }
                catch (InvalidOperationException) { }
            }, null, -1, false);
            try { Application.Run(dashboard); }
            finally { wait.Unregister(null); }
        }
    }

    private static int SelfTest()
    {
        var demo = new DemoSocket();
        demo.Send("demo", "switch_1", false);
        var status = demo.Status("demo").ToArray();
        if (!Equals(TuyaCloud.Read(status[0], "value"), false)) return 1;
        var voltage = TuyaCloud.Rows(TuyaCloud.Read(demo.Specification("demo"), "status"))
            .Single(row => TuyaCloud.Str(row, "code") == "cur_voltage");
        if (Dashboard.Measurement(status[2], voltage) != 231.6.ToString("0.###") + " В") return 2;
        var signature = TuyaCloud.Signature("test-client", "test-secret", null, "1700000000000",
            "test-nonce", "GET", "/v1.0/token?grant_type=1", new byte[0]);
        return signature == "894CBEED6BBC4D49857296FAE67F8F58E26A11FA43446B2C2943CEADD40A6D97" ? 0 : 3;
    }
}

internal sealed class Dashboard : Form
{
    private static readonly Color Ink = Theme.Text;
    private static readonly Color Muted = Theme.Muted;
    private static readonly Color Green = Theme.Accent;
    private static readonly Color Surface = Theme.Surface;
    private static readonly string SettingsPath = AppStorage.FilePath("connection.dat");
    private static readonly string LanPath = Path.Combine(Path.GetDirectoryName(SettingsPath), "lan.dat");
    private static readonly string EnergyPath = Path.Combine(Path.GetDirectoryName(SettingsPath), "energy.dat");
    private readonly ListBox list = new ListBox();
    private readonly Dictionary<string,string> deviceStates=new Dictionary<string,string>();
    private int hoveredDevice=-1;
    private readonly Label title = LabelFor("Ваши устройства", 21, Ink);
    private readonly Label subtitle = LabelFor("", 10, Muted);
    private readonly Label notice = LabelFor("Добавьте устройство через +", 10, Muted);
    private readonly FlowLayoutPanel controls = new FlowLayoutPanel();
    private readonly FlowLayoutPanel meters = new FlowLayoutPanel();
    private readonly ListView readings = new BufferedReadings();
    private readonly Panel body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly Button details = ButtonFor("Параметры устройства");
    private readonly Button refresh = ButtonFor("Обновить");
    private readonly ThemeButton add = (ThemeButton)ButtonFor("Добавить");
    private readonly NotifyIcon tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "Tuya Desk" };
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValue = "TuyaDesk";
    private readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    private readonly ContextMenuStrip addMenu = new ContextMenuStrip();
    private readonly ToolTip headerHelp = new ToolTip();
    private FormWindowState lastVisibleState;
    private bool restoringFromTray;
    private bool exitRequested;
    private readonly ThemeButton solar = (ThemeButton)ButtonFor("Solar of Things");
    private SolarView solarView;
    private const string InverterDeviceId = "__invloc";
    private InverterLocalView inverterLocalView;
    private TaskbarMeters taskbarMeters;
    private readonly Button widget = ButtonFor("M");
    private readonly Button exitWidget = ButtonFor("М", true);
    private readonly Button toggleSidebar = ButtonFor("‹");
    private readonly CheckBox auto = new ThemeCheckBox { Text = "Tuya · авто 10 с", AutoSize = true, Checked = true,
        AccessibleName = "Автообновление каждые 10 секунд" };
    private readonly Timer timer = new Timer { Interval = 10000 };
    private readonly List<Action<Data[], Data[]>> valueUpdates = new List<Action<Data[], Data[]>>();
    private TaskCompletionSource<bool> polling;
    private string viewShape;
    private ITuya api;
    private Data specification = new Data();
    private bool busy;
    private bool live;
    private string[] saved;
    private readonly List<LanProfile> localProfiles = new List<LanProfile>();
    private EnergyHistory energy = new EnergyHistory(new Dictionary<string, Dictionary<string, double>>());
    private EnergyHistory demoEnergy = new EnergyHistory(new Dictionary<string, Dictionary<string, double>>());
    private LightWheel lightWheel;
    private Data[] latestStatus;
    private bool compact;
    private bool narrowSidebar;
    private Rectangle normalBounds;
    private FormWindowState normalState;
    private readonly Font compactTitle = new Font("Segoe UI", 15, FontStyle.Bold);
    private readonly Font fullTitle = new Font("Segoe UI", 21, FontStyle.Bold);

    internal Dashboard(bool startInTray = false)
    {
        Text = "Tuya Desk";
        Font = new Font("Segoe UI", 10);
        ForeColor = Ink;
        BackColor = Theme.Background;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        tray.Icon = Icon;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1110, 780);
        MinimumSize = new Size(850, 580);
        AutoScaleMode = AutoScaleMode.Dpi;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 252));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        var bar = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(12, 4, 12, 0),
            ColumnCount = 3, RowCount = 2 };
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        bar.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        var brandGroup = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        widget.AutoSize = false;
        widget.Size = new Size(34, 33);
        widget.Padding = Padding.Empty;
        widget.AccessibleName = "Режим виджета";
        auto.Margin = new Padding(5, 10, 0, 0);
        brandGroup.Controls.AddRange(new Control[] { widget, auto });
        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Margin = Padding.Empty, Padding = new Padding(2, 7, 0, 0) };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 21));
        heading.Controls.Add(brandGroup, 0, 0);
        notice.AutoSize = false;
        notice.AutoEllipsis = true;
        notice.Dock = DockStyle.Fill;
        notice.Margin = new Padding(4, 0, 5, 0);
        notice.TextAlign = ContentAlignment.MiddleLeft;
        notice.TextChanged += delegate { headerHelp.SetToolTip(notice, notice.Text); };
        headerHelp.SetToolTip(notice, notice.Text);
        bar.Controls.Add(notice,0,1);bar.SetColumnSpan(notice,3);
        bar.Controls.Add(heading, 0, 0);
        var pageActions = new Panel { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 6, 0) };
        var deviceActions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false,
            Padding = new Padding(0, 16, 2, 0) };
        deviceActions.Controls.Add(refresh);
        var globalSettings=ButtonFor("Настройки");globalSettings.Click+=delegate {if(inverterLocalView!=null)inverterLocalView.ShowSettings();};deviceActions.Controls.Add(globalSettings);
        pageActions.Controls.Add(deviceActions);
        bar.Controls.Add(pageActions, 1, 0);
        add.AutoSize = false;
        add.Size = new Size(123, 39);
        add.Padding = Padding.Empty;
        add.Margin = Padding.Empty;
        add.PlusGlyph = true;
        add.AccessibleName = "Добавить устройство";
        headerHelp.SetToolTip(add, "Добавить устройство");
        headerHelp.SetToolTip(widget, "Режим виджета");
        add.Anchor = AnchorStyles.Right;
        bar.Controls.Add(add, 2, 0);
        root.Controls.Add(bar, 0, 0);
        root.SetColumnSpan(bar, 2);

        var sidebar = new RoundedSidebar { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Surface,
            Margin = new Padding(12, 10, 0, 10), Padding = new Padding(14, 16, 14, 12) };
        sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        var deviceHeading = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0, 4, 0, 4) };
        var deviceLabel = LabelFor("Устройства", 11, Green);
        deviceLabel.AutoSize = false;
        deviceLabel.Dock = DockStyle.Fill;
        deviceLabel.TextAlign = ContentAlignment.MiddleLeft;
        deviceHeading.Controls.Add(deviceLabel);
        toggleSidebar.AutoSize = false;
        toggleSidebar.MinimumSize = new Size(29, 29);
        toggleSidebar.Size = new Size(29, 29);
        toggleSidebar.Padding = Padding.Empty;
        toggleSidebar.Dock = DockStyle.Right;
        toggleSidebar.AccessibleName = "Свернуть боковую панель";
        toggleSidebar.Click += delegate
        {
            narrowSidebar = !narrowSidebar;
            ApplySidebarLayout(root, sidebar);
        };
        deviceHeading.Controls.Add(toggleSidebar);
        exitWidget.MinimumSize = new Size(29, 29);
        exitWidget.AutoSize = false;
        exitWidget.Size = new Size(29, 29);
        exitWidget.Padding = Padding.Empty;
        exitWidget.Dock = DockStyle.Right;
        exitWidget.AccessibleName = "Вернуться в полное окно";
        exitWidget.Visible = false;
        deviceHeading.Controls.Add(exitWidget);
        sidebar.Controls.Add(deviceHeading, 0, 0);
        list.Dock = DockStyle.Fill;
        list.BackColor = Surface;
        list.ForeColor = Ink;
        list.BorderStyle = BorderStyle.None;
        list.HorizontalScrollbar = false;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = 36;
        list.DrawItem += delegate(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            using (var background = new SolidBrush(Surface)) e.Graphics.FillRectangle(background, e.Bounds);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var bounds = Rectangle.Inflate(e.Bounds, -2, -2);
            var selected = (e.State & DrawItemState.Selected) != 0 && (solarView == null || !solarView.Visible);
            if (selected) Theme.Fill(e.Graphics, bounds, 11, Theme.Raised);
            bounds.Inflate(-8, 0);
            var device=(Device)list.Items[e.Index];string state;deviceStates.TryGetValue(device.Id,out state);
            var indicator=state=="Подключено"?Theme.Accent:state=="Нет ответа"?Color.FromArgb(255,178,102):Theme.Muted;
            using(var brush=new SolidBrush(indicator))e.Graphics.FillEllipse(brush,bounds.Left,bounds.Top+bounds.Height/2-3,6,6);
            bounds.X+=16;bounds.Width-=16;
            TextRenderer.DrawText(e.Graphics, device.Name, list.Font, bounds, selected ? Green : Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        list.MouseMove+=delegate(object sender,MouseEventArgs e){int index=list.IndexFromPoint(e.Location);if(index==hoveredDevice)return;hoveredDevice=index;if(index<0){headerHelp.SetToolTip(list,"");return;}var device=(Device)list.Items[index];string state;if(!deviceStates.TryGetValue(device.Id,out state))state=device.Id==InverterDeviceId?"Состояние RWB1 и JBD — на экране InvLoc":device.HasOnlineStatus?(device.Online?"В сети по данным Tuya":"Не в сети по данным Tuya"):"Ожидаю проверку связи";headerHelp.SetToolTip(list,device.Name+" · "+state);};
        list.MouseLeave+=delegate {hoveredDevice=-1;};
        sidebar.Controls.Add(list, 0, 1);
        solar.Dock = DockStyle.Fill;
        solar.Padding = Padding.Empty;
        sidebar.Controls.Add(solar, 0, 2);
        root.Controls.Add(sidebar, 0, 1);

        var detail = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 14, 12, 10), ColumnCount = 1, RowCount = 5 };
        detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        detail.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        title.MaximumSize = new Size(540, 0);
        subtitle.Margin = new Padding(4, 2, 0, 14);
        detail.Controls.Add(title, 0, 0);
        detail.Controls.Add(subtitle, 0, 1);
        meters.Dock = DockStyle.Fill;
        meters.AutoSize = true;
        meters.WrapContents = true;
        detail.Controls.Add(meters, 0, 2);
        controls.Dock = DockStyle.Fill;
        controls.AutoSize = true;
        controls.MaximumSize = new Size(0, 150);
        controls.FlowDirection = FlowDirection.TopDown;
        controls.WrapContents = false;
        controls.AutoScroll = true;
        detail.Controls.Add(controls, 0, 3);
        detail.Controls.Add(body, 0, 4);
        readings.Dock = DockStyle.Fill;
        readings.View = View.Details;
        readings.FullRowSelect = true;
        readings.BackColor = Surface;
        readings.ForeColor = Ink;
        readings.BorderStyle = BorderStyle.None;
        readings.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        readings.Columns.Add("Параметр", 220);
        readings.Columns.Add("Значение", 265);
        readings.Columns.Add("Код",125);
        details.Anchor = AnchorStyles.Left;
        details.Click += delegate { ShowReadings(); };
        var pageHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        pageHost.Controls.Add(detail);
        root.Controls.Add(pageHost, 1, 1);
        Action syncPageActions = () =>
        {
            var showingSolar = solarView != null && solarView.Visible;
            var showingInverter = inverterLocalView != null && inverterLocalView.Visible;
            deviceActions.Visible = true;refresh.Visible = !showingSolar && !showingInverter;
            if (solarView != null) solarView.PlaceToolbar(showingSolar && !compact ? pageActions : null);
        };
        Action showDevices = () =>
        {
            if (solarView != null) solarView.Hide();
            if (inverterLocalView != null) inverterLocalView.Hide();
            syncPageActions();
            detail.Show();
            solar.SetPrimary(false);
            list.Invalidate();
        };

        addMenu.Items.Add("Локальная сеть", null, async delegate { showDevices(); await OpenLan(); });
        addMenu.Items.Add("Tuya Cloud", null, async delegate { showDevices(); await Connect(); });
        addMenu.BackColor = Surface;
        addMenu.ForeColor = Ink;
        addMenu.ShowImageMargin = false;
        add.Click += delegate { addMenu.Show(add, new Point(0, add.Height + 3)); };
        tray.ContextMenuStrip = trayMenu;
        trayMenu.Items.Add("Открыть Tuya Desk", null, delegate { RestoreFromTray(); });
        trayMenu.Items.Add("Настройки приложения",null,delegate {if(inverterLocalView!=null)inverterLocalView.ShowSettings();});
        var startup = new ToolStripMenuItem("Автозапуск Windows");
        trayMenu.Items.Add(startup);
        trayMenu.Opening += delegate
        {
            using (var key = Registry.CurrentUser.OpenSubKey(StartupKey))
                startup.Checked = key != null && key.GetValue(StartupValue) is string;
        };
        startup.Click += delegate
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(StartupKey))
                {
                    if (startup.Checked) key.DeleteValue(StartupValue, false);
                    else key.SetValue(StartupValue, "\"" + Application.ExecutablePath + "\" --tray");
                }
                startup.Checked = !startup.Checked;
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, "Автозапуск Tuya Desk");
            }
        };
        var taskbarToggle = new ToolStripMenuItem("Виджеты на панели задач") { Checked = true, CheckOnClick = true };
        trayMenu.Items.Add(taskbarToggle);
        taskbarToggle.CheckedChanged += delegate { if (taskbarMeters != null) taskbarMeters.EnabledOnTaskbar = taskbarToggle.Checked; };
        trayMenu.Opening += delegate { if (taskbarMeters != null) taskbarToggle.Checked = taskbarMeters.EnabledOnTaskbar; };
        trayMenu.Items.Add("Выход", null, delegate { exitRequested = true; Close(); });
        trayMenu.ShowImageMargin = false;
        tray.DoubleClick += delegate { RestoreFromTray(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (exitRequested || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            HideInTray();
        };
        Resize += delegate
        {
            if (restoringFromTray) return;
            if (WindowState == FormWindowState.Minimized) HideInTray();
            else lastVisibleState = WindowState;
        };
        solar.Click += delegate
        {
            if(!AppFeatures.Current.Solar)return;
            if (solarView != null && solarView.Visible)
            {
                showDevices();
                return;
            }
            if (solarView == null)
            {
                solarView = new SolarView { Visible = false };
                pageHost.Controls.Add(solarView);
            }
            detail.Hide();
            if (inverterLocalView != null) inverterLocalView.Hide();
            solarView.Show();
            syncPageActions();
            solar.SetPrimary(true);
            list.Invalidate();
        };
        Action showInverter = delegate
        {
            if (inverterLocalView != null && inverterLocalView.Visible) return;
            if (inverterLocalView == null)
            {
                inverterLocalView = new InverterLocalView { Visible = false };
                pageHost.Controls.Add(inverterLocalView);
            }
            detail.Hide();
            if (solarView != null) solarView.Hide();
            solar.SetPrimary(false);
            inverterLocalView.Show();
            inverterLocalView.BringToFront();
            syncPageActions();
            list.Invalidate();
        };
        widget.Click += delegate { SetWidgetMode(true, root, bar, sidebar, detail); syncPageActions(); };
        exitWidget.Click += delegate { SetWidgetMode(false, root, bar, sidebar, detail); syncPageActions(); };
        refresh.Click += async delegate
        {
            if (Selected != null) await Poll(false);
            else await Run(async () => await LoadDevices(api, live));
        };
        list.SelectedIndexChanged += async delegate
        {
            if (InverterSelected) { showInverter(); return; }
            if (!busy) showDevices();
            await Run(async () => await LoadSelection(true));
        };
        list.MouseClick += delegate(object sender, MouseEventArgs e)
        {
            if (InverterSelected) { showInverter(); return; }
            if (e.Button == MouseButtons.Left && list.IndexFromPoint(e.Location) != ListBox.NoMatches) showDevices();
        };
        list.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && InverterSelected) { showInverter(); return; }
            if (e.KeyCode == Keys.Enter && Selected != null) showDevices();
        };
        auto.CheckedChanged += delegate { timer.Enabled = auto.Checked && AppFeatures.Current.TuyaPolling; };
        timer.Tick += async delegate { await Poll(true); };
        Action applyFeatures=delegate {
            timer.Enabled=auto.Checked && AppFeatures.Current.TuyaPolling;auto.Enabled=AppFeatures.Current.TuyaPolling;
            if(taskbarMeters!=null)taskbarMeters.ApplyFeatures();
            if(!AppFeatures.Current.TuyaPolling)Task.Run((Action)TuyaLan.StopWorker);
            solar.Enabled=AppFeatures.Current.Solar;
            if(!AppFeatures.Current.Solar && solarView!=null){solarView.PlaceToolbar(null);solarView.Dispose();solarView=null;showDevices();syncPageActions();}
        };
        AppFeatures.Changed+=applyFeatures;
        FormClosed += delegate { timer.Dispose(); TuyaLan.StopWorker(); };
        Disposed += delegate
        {
            AppFeatures.Changed-=applyFeatures;
            if (taskbarMeters != null) taskbarMeters.Dispose();
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
            addMenu.Dispose();
            headerHelp.Dispose();
            compactTitle.Dispose();
            fullTitle.Dispose();
        };
        list.Items.Add(new Device(new Data { { "id", InverterDeviceId }, { "name", "InvLoc" } }));
        Shown += async delegate
        {
            taskbarMeters = new TaskbarMeters(RestoreFromTray);
            taskbarMeters.Show();
            if (inverterLocalView == null)
            {
                inverterLocalView = new InverterLocalView { Visible = false };
                pageHost.Controls.Add(inverterLocalView);
            }
            inverterLocalView.EditWidgetSettings=owner=>taskbarMeters.EditStyle(owner);
            taskbarMeters.SettingsRequested=section=>inverterLocalView.ShowSettings(section);
            inverterLocalView.CardsUpdated += delegate(InverterCards cards, DateTime at) { taskbarMeters.UpdateInverter(cards, at); };
            inverterLocalView.AutonomyUpdated+=delegate(string value){taskbarMeters.UpdateAutonomy(value);};
            inverterLocalView.ChargeTimeUpdated+=delegate(string value){taskbarMeters.UpdateChargeTime(value);};
            inverterLocalView.SampleReceived+=delegate(string command,DateTime at){taskbarMeters.UpdateSampleTime(command,at);};
            inverterLocalView.EnsurePolling();
            if(Environment.GetCommandLineArgs().Contains("--invloc-preview")){list.SelectedIndex=list.Items.Count-1;showInverter();}
            var previewArgs=Environment.GetCommandLineArgs();var previewIndex=Array.IndexOf(previewArgs,"--settings-preview");if(previewIndex>=0)inverterLocalView.ShowSettings(previewIndex+1<previewArgs.Length?previewArgs[previewIndex+1]:"Функции");
            applyFeatures();
            tray.Visible = true;
            if (startInTray) HideInTray();
            try
            {
                if(File.Exists(LanPath))localProfiles.AddRange(ReadProtected<LanProfile[]>(LanPath));
                LoadSavedCloudSettings();
                if(localProfiles.Count>0)await Run(()=>LoadDevices(new TuyaLan(localProfiles),true));
                else if(saved!=null && saved.Length==4)await Run(()=>LoadDevices(CreateCloud(saved),true));
                else await Run(()=>LoadDevices(new DemoSocket(),false));
            }
            catch (Exception error) { notice.Text = "Проверьте сохранённое подключение. " + error.Message; }
        };
        timer.Enabled = auto.Checked && AppFeatures.Current.TuyaPolling;
        solar.Enabled=AppFeatures.Current.Solar;
        SetBusy(false);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyCaption(Handle);
    }

    private void HideInTray()
    {
        if (IsDisposed || !Visible) return;
        if (WindowState != FormWindowState.Minimized) lastVisibleState = WindowState;
        tray.Visible = true;
        Hide();
    }

    internal void RestoreFromTray()
    {
        if (IsDisposed) return;
        restoringFromTray = true;
        try
        {
            Show();
            WindowState = lastVisibleState;
            Activate();
        }
        finally { restoringFromTray = false; }
    }

    private void SetWidgetMode(bool enabled, TableLayoutPanel root, Control bar, TableLayoutPanel sidebar, Control detail)
    {
        if (busy || compact == enabled) return;
        var draft = lightWheel != null && lightWheel.Editing ? lightWheel.Value : null;
        SuspendLayout();
        try
        {
            compact = enabled;
            if (enabled)
            {
                normalState = WindowState;
                normalBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                var area = Screen.FromControl(this).WorkingArea;
                WindowState = FormWindowState.Normal;
                MinimumSize = new Size(470, 385);
                ClientSize = new Size(474, 365);
                Location = new Point(
                    Math.Max(area.Left, Math.Min(normalBounds.Left, area.Right - Width)),
                    Math.Max(area.Top, Math.Min(normalBounds.Top, area.Bottom - Height)));
            }
            root.RowStyles[0].Height = enabled ? 0 : 81;
            ApplySidebarLayout(root, sidebar);
            detail.Padding = enabled ? new Padding(6, 6, 5, 5) : new Padding(18, 14, 12, 10);
            bar.Visible = auto.Visible = !enabled;
            subtitle.Visible = !enabled;
            exitWidget.Visible = enabled;
            title.Font = enabled ? compactTitle : fullTitle;
            title.MaximumSize = enabled ? new Size(288, 0) : new Size(540, 0);
            subtitle.Margin = enabled ? new Padding(4, 0, 0, 3) : new Padding(4, 2, 0, 14);
            Text = enabled ? "Tuya Desk · Виджет" : "Tuya Desk";
            if (!enabled)
            {
                MinimumSize = new Size(850, 580);
                Bounds = normalBounds;
                WindowState = normalState;
            }
            if (inverterLocalView != null) inverterLocalView.SetCompact(enabled);
            if (latestStatus != null && Selected != null) Render(latestStatus, draft);
        }
        finally { ResumeLayout(true); }
        if (enabled) exitWidget.Focus();
        else widget.Focus();
    }

    private void ApplySidebarLayout(TableLayoutPanel root, TableLayoutPanel sidebar)
    {
        var narrow = compact || narrowSidebar;
        root.SuspendLayout();
        sidebar.SuspendLayout();
        try
        {
            root.ColumnStyles[0].Width = narrow ? 150 : 252;
            sidebar.Padding = narrow ? new Padding(9, 5, 9, 5) : new Padding(14, 16, 14, 12);
            sidebar.Margin = narrow ? new Padding(6, 6, 0, 6) : new Padding(12, 10, 0, 10);
            sidebar.ColumnStyles[0].SizeType = narrow ? SizeType.Absolute : SizeType.Percent;
            sidebar.ColumnStyles[0].Width = narrow ? 126 : 100;
            list.ItemHeight = narrow ? 30 : 36;
            toggleSidebar.Visible = !compact;
            toggleSidebar.Text = narrowSidebar ? "›" : "‹";
            toggleSidebar.AccessibleName = narrowSidebar ? "Развернуть боковую панель" : "Свернуть боковую панель";
        }
        finally
        {
            sidebar.ResumeLayout(true);
            root.ResumeLayout(true);
        }
    }

    private bool InverterSelected { get { var item = list.SelectedItem as Device; return item != null && item.Id == InverterDeviceId; } }
    private Device Selected { get { return InverterSelected ? null : list.SelectedItem as Device; } }

    private void SetBusy(bool value)
    {
        busy = value;
        list.Enabled = add.Enabled = !value;
        widget.Enabled = exitWidget.Enabled = !value;
        refresh.Enabled = !value && api != null;
        controls.Enabled = !value && Selected != null && Selected.Online;
        body.Enabled = !value;
    }

    private async Task Run(Func<Task> action, bool showProgress = true)
    {
        if (polling != null) await polling.Task;
        if (IsDisposed) return;
        if (busy) return;
        busy = true;
        if (showProgress) SetBusy(true);
        if (showProgress) notice.Text = "Связь с устройствами…";
        try { await action(); }
        catch (Exception error)
        {
            if (!IsDisposed) notice.Text = error.Message;
        }
        finally
        {
            busy = false;
            if (!IsDisposed && showProgress) SetBusy(false);
        }
    }

    private async Task Poll(bool sampleOtherSockets)
    {
        if(sampleOtherSockets && !AppFeatures.Current.TuyaPolling)return;
        if (busy || polling != null || (Selected == null && !InverterSelected)) return;
        var completion = polling = new TaskCompletionSource<bool>();
        try
        {
            if (InverterSelected) { if (sampleOtherSockets) await SampleOtherSockets(); return; }
            try { await LoadSelection(false); }
            catch (Exception error) { if (!IsDisposed) notice.Text = error.Message; }
            if (sampleOtherSockets && !IsDisposed) await SampleOtherSockets();
        }
        catch (Exception error) { if (!IsDisposed) notice.Text = error.Message; }
        finally { polling = null; completion.SetResult(true); }
    }

    private static TuyaCloud CreateCloud(string[] values)
    {
        return new TuyaCloud(int.Parse(values[0]), values[1], values[2], values[3]);
    }

    private static T ReadProtected<T>(string path)
    {
        var bytes = AppStorage.Unprotect(File.ReadAllBytes(path));
        return new JavaScriptSerializer().Deserialize<T>(Encoding.UTF8.GetString(bytes));
    }

    private static void SaveProtected(string path, object value)
    {
        var json = new JavaScriptSerializer().Serialize(value);
        var bytes = AppStorage.Protect(Encoding.UTF8.GetBytes(json));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { File.Delete(temporary); }
    }

    private async Task OpenLan()
    {
        var current = Selected;
        var profile = current == null ? null : localProfiles.FirstOrDefault(device => device.Id == current.Id);
        var known = localProfiles.ToDictionary(device => device.Id, StringComparer.Ordinal);
        if (live)
        {
            foreach (var device in list.Items.Cast<Device>().Where(item => !item.Subdevice && item.Id != InverterDeviceId))
            {
                if (!known.ContainsKey(device.Id))
                    known.Add(device.Id, new LanProfile { Name = device.Name, Id = device.Id, Key = device.Key,
                        Version = "3.3", SwitchDp = 1, Metering = device.Category == "cz" });
            }
            if (profile == null && current != null) known.TryGetValue(current.Id, out profile);
        }
        using (var dialog = new LanDialog(profile, known, localProfiles.Count > 0, FetchLocalKey))
        {
            var result = dialog.ShowDialog(this);
            if (result != DialogResult.OK && result != DialogResult.Yes) return;
            await Run(async () =>
            {
                string selectedId = null;
                if (result == DialogResult.OK)
                {
                    var device = dialog.Profile;
                    var updated = localProfiles.Where(item => item.Id != device.Id).Concat(new[] { device }).ToArray();
                    SaveProtected(LanPath, updated);
                    localProfiles.Clear();
                    localProfiles.AddRange(updated);
                    selectedId = device.Id;
                }
                await LoadDevices(new TuyaLan(localProfiles), false, selectedId);
            });
        }
    }

    private void LoadSavedCloudSettings()
    {
        if (saved == null && File.Exists(SettingsPath))
        {
            try { saved = ReadProtected<string[]>(SettingsPath); }
            catch (CryptographicException) { }
        }
    }

    private void RememberCloudSettings(string[] values, bool remember)
    {
        if (remember) SaveProtected(SettingsPath, values);
        else File.Delete(SettingsPath);
        saved = values;
    }

    private async Task<string> FetchLocalKey(IWin32Window owner, string deviceId, bool interactive)
    {
        LoadSavedCloudSettings();
        var values = saved;
        bool? remember = null;
        if (values == null || values.Length != 4)
        {
            if (!interactive) return null;
            using (var dialog = new ConnectionDialog(null))
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
                values = dialog.Values;
                remember = dialog.Remember;
            }
        }
        var cloud = CreateCloud(values);
        var row = await Task.Run(() => cloud.Devices().FirstOrDefault(device =>
            TuyaCloud.Str(device, "id") == deviceId && !Equals(TuyaCloud.Read(device, "sub"), true)));
        if (remember.HasValue) RememberCloudSettings(values, remember.Value);
        if (row == null)
            throw new InvalidOperationException("Устройство не найдено в проекте Tuya. Проверьте привязку аккаунта и UID.");
        var localKey = TuyaCloud.Str(row, "local_key");
        if (Encoding.UTF8.GetByteCount(localKey) != 16)
            throw new InvalidOperationException("Tuya Cloud не вернула Local Key для этого устройства.");
        return localKey;
    }

    private async Task Connect()
    {
        LoadSavedCloudSettings();
        using (var dialog = new ConnectionDialog(saved))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var values = dialog.Values;
            await Run(async () =>
            {
                await LoadDevices(CreateCloud(values), true);
                if (IsDisposed) return;
                RememberCloudSettings(values, dialog.Remember);
            });
        }
    }

    private async Task LoadDevices(ITuya source, bool connected, string selectedId = null)
    {
        var previousItem = list.SelectedItem as Device;
        var previous = selectedId ?? (previousItem == null ? "" : previousItem.Id);
        var devices = await Task.Run(() => source.Devices().Select(row => new Device(row)).ToArray());
        if (IsDisposed) return;
        api = source;
        live = connected;
        list.BeginUpdate();
        list.Items.Clear();
        list.Items.AddRange(devices);
        list.Items.Add(new Device(new Data { { "id", InverterDeviceId }, { "name", "InvLoc" } }));
        var index = previous == InverterDeviceId ? list.Items.Count - 1 : Array.FindIndex(devices, device => device.Id == previous);
        list.SelectedIndex = Math.Max(index, 0);
        list.EndUpdate();
        await LoadSelection(true);
    }

    private async Task LoadSelection(bool loadSpecification)
    {
        if (InverterSelected) return;
        var device = Selected;
        var source = api;
        if (loadSpecification)
        {
            specification = new Data();
            ClearDetail();
        }
        if (device == null)
        {
            title.Text = "Устройства не найдены";
            subtitle.Text = "Проверьте привязку аккаунта в облачном проекте Tuya.";
            notice.Text = "Tuya не вернула устройств для этого UID.";
            return;
        }
        title.Text = device.Name;
        var isLan = source is TuyaLan;
        if (loadSpecification) subtitle.Text = isLan ? "Локальная сеть · подключение…"
            : !live ? "ДЕМО · данные имитируются" : device.Online ? "В сети · Tuya Cloud" : "Не в сети · последние данные Tuya";
        string specError = null;
        if (loadSpecification && !isLan)
        {
            try { specification = await Task.Run(() => source.Specification(device.Id)); }
            catch (Exception error) { specError = error.Message; }
            if (IsDisposed) return;
        }
        Data[] status;
        try
        {
            status = await Task.Run(() => source.Status(device.Id).ToArray());
            if (isLan) specification = source.Specification(device.Id);
        }
        catch
        {
            if (!IsDisposed)
            {
                if (loadSpecification) ClearDetail();
                if (isLan) subtitle.Text = "Локальная сеть · нет ответа";
                deviceStates[device.Id]="Нет ответа";list.Invalidate();
            }
            throw;
        }
        if (IsDisposed) return;
        deviceStates[device.Id]="Подключено";list.Invalidate();
        UpdateTaskbarRoze(device.Name, status, specification);
        if (Selected != device || api != source) return;
        if (isLan) subtitle.Text = "Подключено по локальной сети";
        UpdateOrRender(status);
        notice.Text = specError == null
            ? "Обновлено " + DateTime.Now.ToString("HH:mm:ss")
            : "Схема команд недоступна. " + specError;
    }

    private static void ClearPanel(Control panel)
    {
        while (panel.Controls.Count > 0) panel.Controls[0].Dispose();
    }

    private void ClearDetail()
    {
        latestStatus = null;
        viewShape = null;
        valueUpdates.Clear();
        body.Controls.Remove(readings);
        controls.Controls.Remove(details);
        ClearPanel(body);
        lightWheel = null;
        ClearPanel(controls);
        ClearPanel(meters);
        meters.Visible = false;
        readings.Items.Clear();
    }

    private void Render(Data[] status, LightSetting draft = null)
    {
        if (Selected == null) return;
        var showRaw = readings.Parent == body && details.Parent == controls;
        ClearDetail();
        latestStatus = status;
        var metadata = TuyaCloud.Rows(TuyaCloud.Read(specification, "status")).ToArray();
        var electrical = status.Any(point => TuyaCloud.Str(point, "code") == "cur_power");
        var lanSource = api as TuyaLan;
        var light = lanSource == null ? null : lanSource.CurrentLight(Selected.Id);
        viewShape = ViewShape(status, metadata, light);
        controls.AutoScroll = light == null && !electrical;
        foreach (var point in status)
        {
            var code = TuyaCloud.Str(point, "code");
            var definition = FindPoint(metadata, code);
            var measurement = Measurement(point, definition);
            if (measurement != null && !electrical) meters.Controls.Add(BoundMetric(PointName(code), code, status, metadata));
            var row = new ListViewItem(new[] { PointName(code), ReadingText(point, definition), code });
            row.ToolTipText=PointName(code)+" · "+code;readings.Items.Add(row);
            valueUpdates.Add((values, definitions) =>
            {
                var next = ReadingText(FindPoint(values, code), FindPoint(definitions, code));
                if (row.SubItems[1].Text != next) row.SubItems[1].Text = next;
            });
        }
        foreach (var function in TuyaCloud.Rows(TuyaCloud.Read(specification, "functions")))
        {
            var code = TuyaCloud.Str(function, "code");
            if (light != null && (code == "led_color" || code == "led_brightness")) continue;
            AddCommand(function, status);
        }
        if(controls.Controls.Count>0&&!compact){var groupTitle=LabelFor("Управление устройством",10,Theme.Accent);groupTitle.Margin=new Padding(0,4,0,8);controls.Controls.Add(groupTitle);controls.Controls.SetChildIndex(groupTitle,0);}
        meters.Visible = meters.Controls.Count > 0;
        details.Text = "Параметры устройства";
        if (light != null)
        {
            var lightPage = new TableLayoutPanel { Dock = DockStyle.Top, Height = compact ? 214 : 386, ColumnCount = 1, RowCount = 2 };
            lightPage.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            lightPage.RowStyles.Add(new RowStyle(SizeType.Absolute, compact ? 40 : 49));
            lightWheel = new LightWheel(light, compact, draft) { Dock = DockStyle.Fill, Margin = Padding.Empty };
            valueUpdates.Add((values, definitions) => lightWheel.UpdateFromDevice(((TuyaLan)api).CurrentLight(Selected.Id)));
            lightPage.Controls.Add(lightWheel, 0, 0);
            var apply = ButtonFor(compact ? "Применить" : "Применить цвет и яркость", true);
            apply.AccessibleName = "Применить цвет и яркость";
            apply.Anchor = AnchorStyles.Right;
            apply.Click += async delegate { await Send("led_color", lightWheel.Value); };
            lightPage.Controls.Add(apply, 0, 1);
            body.Controls.Add(lightPage);
            if (!compact) controls.Controls.Add(details);
        }
        else if (electrical)
        {
            body.Controls.Add(EnergyPage(status, metadata));
            if (!compact) controls.Controls.Add(details);
        }
        else body.Controls.Add(readings);
        if (showRaw && details.Parent == controls) ShowReadings();
    }

    private static Data FindPoint(IEnumerable<Data> values, string code)
    {
        return values.FirstOrDefault(item => TuyaCloud.Str(item, "code") == code);
    }

    private static string ReadingText(Data point, Data definition)
    {
        var value = TuyaCloud.Read(point, "value");
        return Measurement(point, definition) ?? (value is bool ? ((bool)value ? "Включено" : "Выключено")
            : value == null ? "—" : value is IDictionary || value is IList
                ? new JavaScriptSerializer().Serialize(value) : Convert.ToString(value));
    }

    private string ViewShape(Data[] status, Data[] metadata, LightSetting light)
    {
        var points = status.Select(item =>
        {
            var code = TuyaCloud.Str(item, "code");
            return code + (Measurement(item, FindPoint(metadata, code)) == null ? "" : ":measurement");
        });
        var functions = TuyaCloud.Rows(TuyaCloud.Read(specification, "functions"))
            .Select(item => TuyaCloud.Str(item, "code") + ":" + TuyaCloud.Str(item, "type"));
        return string.Join("|", points.Concat(functions)) + (light == null ? "" : "|wheel");
    }

    private void UpdateOrRender(Data[] status)
    {
        var metadata = TuyaCloud.Rows(TuyaCloud.Read(specification, "status")).ToArray();
        var lan = api as TuyaLan;
        var light = lan == null ? null : lan.CurrentLight(Selected.Id);
        if (viewShape != ViewShape(status, metadata, light))
        {
            Render(status, lightWheel != null && lightWheel.Editing ? lightWheel.Value : null);
            return;
        }
        latestStatus = status;
        foreach (var update in valueUpdates) update(status, metadata);
    }

    private Control BoundMetric(string label, string code, Data[] status, Data[] metadata)
    {
        Func<Data[], Data[], string> formatted = (values, definitions) =>
        {
            var point = FindPoint(values, code);
            return point == null ? "—" : Measurement(point, FindPoint(definitions, code)) ?? "—";
        };
        var card = Metric(label, formatted(status, metadata), compact);
        var value = card.Controls[1];
        valueUpdates.Add((values, definitions) => SetText(value, formatted(values, definitions)));
        return card;
    }

    private static void SetText(Control control, string text)
    {
        if (control.Text != text) control.Text = text;
    }

    internal static Control Metric(string name, string value, bool compact = false)
    {
        var card = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Size = compact ? new Size(140, 56) : new Size(156, 68),
            Padding = new Padding(9, 5, 0, 0), BackColor = Surface, Margin = new Padding(0, 0, 7, 7) };
        Theme.Round(card, 14);
        card.Controls.Add(LabelFor(name, compact ? 8 : 9, Muted));
        var number=LabelFor(value,compact?11:13,Ink);number.Font=new Font("Consolas",compact?11:13,FontStyle.Bold);card.Controls.Add(number);
        return card;
    }

    private void ShowReadings()
    {
        if (body.Controls.Count == 0) return;
        if (readings.Parent == body)
        {
            body.Controls.Remove(readings);
            body.Controls[0].Visible = true;
            details.Text = "Параметры устройства";
        }
        else
        {
            body.Controls[0].Visible = false;
            body.Controls.Add(readings);
            details.Text = "Назад";
        }
    }

    private Control EnergyPage(Data[] status, Data[] metadata)
    {
        var panel=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,WrapContents=true};
        foreach(var code in new[]{"cur_current","cur_power","cur_voltage"})panel.Controls.Add(BoundMetric(PointName(code),code,status,metadata));
        return panel;
    }

    private void UpdateTaskbarRoze(string name, Data[] status, Data schema)
    {
        if (taskbarMeters == null || !string.Equals(name, HardwareOptions.Load().ReferenceSocketName, StringComparison.OrdinalIgnoreCase)) return;
        var definitions = TuyaCloud.Rows(TuyaCloud.Read(schema, "status")).ToArray();
        Func<string, string> read = code => {
            var point = status.FirstOrDefault(p => TuyaCloud.Str(p, "code") == code);
            return point == null ? "—" : Measurement(point, definitions.FirstOrDefault(p => TuyaCloud.Str(p, "code") == code)) ?? "—";
        };
        taskbarMeters.UpdateRoze(read("cur_voltage"), read("cur_power"));
        
    }

    private async Task SampleOtherSockets()
    {
        var source = api as TuyaLan;
        if (source == null || IsDisposed || (Selected == null && !InverterSelected)) return;
        var selected = Selected == null ? "" : Selected.Id;
        foreach (var socket in localProfiles.Where(item => item.Id != selected && item.DeviceType == 0 && item.Metering))
        {
            Data[] status;
            try { status = await Task.Run(() => source.Status(socket.Id).ToArray()); }
            catch (InvalidOperationException) { continue; }
            catch (TimeoutException) { continue; }
            if (IsDisposed) return;
            UpdateTaskbarRoze(socket.Name, status, source.Specification(socket.Id));
        }
    }

    private void AddCommand(Data function, Data[] status)
    {
        var code = TuyaCloud.Str(function, "code");
        if (code.Length == 0) return;
        var type = TuyaCloud.Str(function, "type").ToLowerInvariant();
        var meta = TuyaCloud.Metadata(function);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 3) };
        var label = LabelFor(PointName(code), 10, Ink);
        label.AutoSize = false;
        label.Size = new Size(compact ? 70 : 190, 37);
        label.TextAlign = ContentAlignment.MiddleLeft;
        row.Controls.Add(label);
        var point = status.FirstOrDefault(item => TuyaCloud.Str(item, "code") == code);
        var current = point == null ? null : TuyaCloud.Read(point, "value");
        if (type == "boolean")
        {
            var on = ButtonFor(compact ? "+" : "Включить", Equals(current, true));
            var off = ButtonFor(compact ? "−" : "Выключить", Equals(current, false));
            if (compact)
            {
                on.AutoSize = off.AutoSize = false;
                on.Size = off.Size = new Size(34, 33);
            }
            on.AccessibleName = "Включить " + PointName(code);
            off.AccessibleName = "Выключить " + PointName(code);
            on.Click += async delegate { await Send(code, true); };
            off.Click += async delegate { await Send(code, false); };
            row.Controls.AddRange(new Control[] { on, off });
            valueUpdates.Add((values, definitions) =>
            {
                var updated = FindPoint(values, code);
                var state = updated == null ? null : TuyaCloud.Read(updated, "value");
                ((ThemeButton)on).SetPrimary(Equals(state, true));
                ((ThemeButton)off).SetPrimary(Equals(state, false));
            });
        }
        else if (type == "enum" && TuyaCloud.Read(meta, "range") is IList)
        {
            var input = new ComboBox { Width = 148, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(4, 8, 4, 0) };
            input.Items.AddRange(((IList)TuyaCloud.Read(meta, "range")).Cast<object>().OfType<string>().ToArray());
            input.SelectedItem = current;
            var apply = ButtonFor("Применить");
            apply.Enabled = input.SelectedIndex >= 0;
            input.SelectedIndexChanged += delegate { apply.Enabled = input.SelectedIndex >= 0; };
            apply.Click += async delegate { if (input.SelectedItem != null) await Send(code, input.SelectedItem); };
            row.Controls.AddRange(new Control[] { input, apply });
            valueUpdates.Add((values, definitions) =>
            {
                var updated = FindPoint(values, code);
                var next = updated == null ? null : TuyaCloud.Read(updated, "value");
                if (Equals(input.SelectedItem, current) && !input.DroppedDown && !Equals(next, current)) input.SelectedItem = next;
                current = next;
            });
        }
        else if (type == "percent" && current is int)
        {
            var input = new NumericUpDown { Minimum = 1, Maximum = 100, Value = Math.Max(1, (int)current),
                Width = 90, Margin = new Padding(4, 8, 4, 0) };
            var apply = ButtonFor("Установить %");
            apply.Click += async delegate { await Send(code, (int)input.Value); };
            row.Controls.AddRange(new Control[] { input, apply });
            valueUpdates.Add((values, definitions) =>
            {
                var updated = FindPoint(values, code);
                var next = updated == null ? null : TuyaCloud.Read(updated, "value");
                if (current is int && next is int && input.Value == Math.Max(1, (int)current))
                    input.Value = Math.Max(1, Math.Min(100, (int)next));
                current = next;
            });
        }
        else if (type == "color")
        {
            var choose = ButtonFor("Выбрать цвет");
            choose.Click += async delegate
            {
                using (var picker = new ColorDialog { FullOpen = true })
                {
                    if (picker.ShowDialog(this) == DialogResult.OK) await Send(code, picker.Color);
                }
            };
            row.Controls.Add(choose);
        }
        else
        {
            row.Dispose();
            return;
        }
        controls.Controls.Add(row);
    }

    private async Task Send(string code, object value)
    {
        var device = Selected;
        if (device == null || !device.Online) return;
        await Run(async () =>
        {
            notice.Text="Отправляю команду · "+device.Name+" · "+PointName(code);
            await Task.Run(() => api.Send(device.Id, code, value));
            await Task.Delay(850);
            if (IsDisposed) return;
            await LoadSelection(false);
            if (IsDisposed || Selected!=device) return;
            var light = value as LightSetting;
            var message = light != null && api is TuyaLan
                ? LightWheel.Same(light, ((TuyaLan)api).CurrentLight(device.Id))
                : readings.Items.Cast<ListViewItem>()
                .Any(row => row.Text == PointName(code) && row.SubItems[1].Text ==
                    (value is bool ? ((bool)value ? "Включено" : "Выключено") : Convert.ToString(value)));
            notice.Text = device.Name+" · "+(message ? "состояние подтверждено" : "команда отправлена, ожидаю подтверждение");
        });
    }

    internal static string Measurement(Data point, Data definition)
    {
        string code = TuyaCloud.Str(point, "code");
        int scale;
        string unit;
        switch (code)
        {
            case "cur_power": scale = 1; unit = "W"; break;
            case "cur_voltage": scale = 1; unit = "V"; break;
            case "cur_current": scale = 0; unit = "mA"; break;
            case "va_temperature": case "temp_current": scale = 1; unit = "°C"; break;
            case "va_humidity": case "humidity_value": scale = 0; unit = "%"; break;
            default: return null;
        }
        double value;
        if (!double.TryParse(TuyaCloud.Str(point, "value"), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return null;
        if (definition != null)
        {
            var meta = TuyaCloud.Metadata(definition);
            int declaredScale;
            if (int.TryParse(TuyaCloud.Str(meta, "scale"), out declaredScale) && declaredScale >= 0 && declaredScale <= 9)
                scale = declaredScale;
            var declaredUnit = TuyaCloud.Str(meta, "unit").Trim();
            if (declaredUnit.Length > 0) unit = declaredUnit;
        }
        value /= Math.Pow(10, scale);
        if (unit == "mA") { value /= 1000; unit = "A"; }
        if (unit == "W") unit = "Вт";
        if (unit == "V") unit = "В";
        if (unit == "A") unit = "А";
        return value.ToString(unit=="Вт"||unit=="W"?"0":"0.###") + " " + unit;
    }

    private static string PointName(string code)
    {
        switch (code)
        {
            case "cur_power": return "Мощность";
            case "cur_voltage": return "Напряжение";
            case "cur_current": return "Ток";
            case "va_temperature": case "temp_current": return "Температура";
            case "va_humidity": case "humidity_value": return "Влажность";
            case "led_brightness": return "Яркость, %";
            case "led_color": return "Цвет";
            case "switch": case "switch_1": case "switch_led": return "Питание";
        }
        return Regex.IsMatch(code, @"^switch_\d+$") ? "Канал " + code.Substring(7) : code;
    }

    internal static void ShowToolWindow(Form window, IWin32Window owner)
    {
        var settingsHost=owner as SettingsWindow;if(settingsHost!=null){settingsHost.Attach(window);return;}
        var control = owner as Control;
        var bounds = control == null ? Screen.PrimaryScreen.WorkingArea : control.Bounds;
        var area = Screen.FromRectangle(bounds).WorkingArea;
        window.StartPosition = FormStartPosition.Manual;
        window.Location = new Point(Math.Max(area.Left, Math.Min(bounds.Left + (bounds.Width-window.Width)/2, area.Right-window.Width)), Math.Max(area.Top, Math.Min(bounds.Top + (bounds.Height-window.Height)/2, area.Bottom-window.Height)));
        window.Show(owner);
    }

    internal static Label LabelFor(string text, float size, Color color)
    {
        return new Label { AutoSize = true, Text = text, ForeColor = color, UseMnemonic = false,
            Font = new Font("Segoe UI", size, size >= 11 ? FontStyle.Bold : FontStyle.Regular) };
    }

    internal static Button ButtonFor(string text, bool primary = false)
    {
        var button = new ThemeButton(primary) { Text = text, AutoSize = true, MinimumSize = new Size(0, 33), Padding = new Padding(10, 0, 10, 0),
            FlatStyle = FlatStyle.Flat, ForeColor = primary ? Theme.Background : Ink,
            Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private sealed class Device
    {
        internal readonly string Id, Name, Key, Category;
        internal readonly bool Online, HasOnlineStatus, Subdevice;
        internal Device(Data row)
        {
            Id = TuyaCloud.Str(row, "id");
            Name = TuyaCloud.Str(row, "name");
            if (Name.Length == 0) Name = Id;
            Key = TuyaCloud.Str(row, "local_key");
            Category = TuyaCloud.Str(row, "category");
            Subdevice = Equals(TuyaCloud.Read(row, "sub"), true);
            HasOnlineStatus = row.ContainsKey("online");
            Online = !HasOnlineStatus || Equals(TuyaCloud.Read(row, "online"), true);
        }
        public override string ToString() { return HasOnlineStatus ? (Online ? "●  " : "○  ") + Name : Name; }
    }
}

internal sealed class ConnectionDialog : Form
{
    private readonly ComboBox region = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox id = new TextBox();
    private readonly TextBox secret = new TextBox { UseSystemPasswordChar = true };
    private readonly TextBox uid = new TextBox();
    private readonly CheckBox remember = new ThemeCheckBox { Text = "Сохранить в папке приложения", AutoSize = true };
    internal bool Remember { get { return remember.Checked; } }
    internal string[] Values { get { return new[] { region.SelectedIndex.ToString(), id.Text.Trim(), secret.Text.Trim(), uid.Text.Trim() }; } }

    internal ConnectionDialog(string[] saved)
    {
        Text = "Подключение к Tuya Cloud";
        Font = new Font("Segoe UI", 10);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(580, 440);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 2 };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 144));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(fields);
        var hint = new Label { Text = "Возьмите ключи облачного проекта Tuya и UID привязанного аккаунта из Tuya Developer Platform.",
            Dock = DockStyle.Fill, Height = 48 };
        fields.Controls.Add(hint, 0, 0);
        fields.SetColumnSpan(hint, 2);
        var portal = new LinkLabel { Text = "Открыть Tuya Developer Platform", AutoSize = true };
        portal.LinkClicked += delegate
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://platform.tuya.com/") { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception error) { MessageBox.Show(this, error.Message, Text); }
        };
        region.Items.AddRange(TuyaCloud.Regions);
        region.SelectedIndex = 0;
        AddField(fields, 1, "Центр данных", region);
        AddField(fields, 2, "Access ID", id);
        var secretRow=new FlowLayoutPanel {AutoSize=true,WrapContents=false};secret.Width=240;
        var showSecret=new ThemeCheckBox {Text="Показать",AutoSize=true};showSecret.CheckedChanged+=delegate {secret.UseSystemPasswordChar=!showSecret.Checked;};secretRow.Controls.Add(secret);secretRow.Controls.Add(showSecret);
        AddField(fields, 3, "Access Secret", secretRow);
        AddField(fields, 4, "UID аккаунта", uid);
        fields.Controls.Add(remember, 0, 5);
        fields.SetColumnSpan(remember, 2);
        fields.Controls.Add(portal, 0, 6);
        fields.SetColumnSpan(portal, 2);
        var submit = Dashboard.ButtonFor("Подключить", true);
        submit.Anchor = AnchorStyles.Right;
        fields.Controls.Add(submit, 1, 7);
        AcceptButton = submit;
        var errors=new ErrorProvider {ContainerControl=this,BlinkStyle=ErrorBlinkStyle.NeverBlink};FormClosed+=delegate {errors.Dispose();};
        submit.Click += delegate
        {
            errors.Clear();bool invalid=false;foreach(var input in new[]{id,secret,uid})if(string.IsNullOrWhiteSpace(input.Text)){errors.SetError(input,"Обязательное поле");if(!invalid)input.Focus();invalid=true;}if(invalid)return;
            if (Values.Skip(1).Any(string.IsNullOrWhiteSpace))
            {
                MessageBox.Show(this, "Заполните Access ID, Access Secret и UID.", Text);
                return;
            }
            DialogResult = DialogResult.OK;
        };
        if (saved != null && saved.Length == 4)
        {
            int index;
            if (int.TryParse(saved[0], out index) && index >= 0 && index < region.Items.Count) region.SelectedIndex = index;
            id.Text = saved[1];
            secret.Text = saved[2];
            uid.Text = saved[3];
            remember.Checked = File.Exists(AppStorage.FilePath("connection.dat"));
        }
        GroupFields(fields,new Dictionary<int,string>{{1,"Облачный проект"},{4,"Привязанный аккаунт"}});
        Theme.Inputs(this);
    }

    internal static void GroupFields(TableLayoutPanel fields,Dictionary<int,string> headings)
    {
        var cells=new List<Tuple<Control,int,int,int>>();foreach(Control control in fields.Controls){var cell=fields.GetPositionFromControl(control);cells.Add(Tuple.Create(control,cell.Column,cell.Row+headings.Keys.Count(k=>k<=cell.Row),fields.GetColumnSpan(control)));}fields.SuspendLayout();fields.Controls.Clear();fields.RowStyles.Clear();foreach(var cell in cells){fields.Controls.Add(cell.Item1,cell.Item2,cell.Item3);fields.SetColumnSpan(cell.Item1,cell.Item4);}foreach(var heading in headings){var label=Dashboard.LabelFor(heading.Value,10,Theme.Accent);label.Margin=new Padding(0,10,0,4);fields.Controls.Add(label,0,heading.Key+headings.Keys.Count(k=>k<heading.Key));fields.SetColumnSpan(label,2);}fields.ResumeLayout(true);
    }

    internal static void AddField(TableLayoutPanel panel, int row, string name, Control input)
    {
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var label = new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left };
        input.Dock = DockStyle.Fill;
        input.Margin = new Padding(3, 5, 3, 6);
        panel.Controls.Add(label, 0, row);
        panel.Controls.Add(input, 1, row);
    }
}

internal sealed class LanDialog : Form
{
    private readonly ComboBox found = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox name = new TextBox();
    private readonly TextBox id = new TextBox();
    private readonly TextBox host = new TextBox();
    private readonly TextBox key = new TextBox { UseSystemPasswordChar = true };
    private readonly ComboBox version = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown relay = new NumericUpDown { Minimum = 1, Maximum = 999, Value = 1 };
    private readonly CheckBox meter = new ThemeCheckBox { Text = "Показывать измерения розетки (DP 18–20)", AutoSize = true, Checked = true };
    private readonly ComboBox kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly NumericUpDown temperature = new NumericUpDown { Minimum = 1, Maximum = 999, Value = 1, Width = 70 };
    private readonly NumericUpDown humidity = new NumericUpDown { Minimum = 1, Maximum = 999, Value = 2, Width = 70 };
    private readonly NumericUpDown temperatureScale = new NumericUpDown { Minimum = 0, Maximum = 3, Value = 1, Width = 55 };
    private readonly NumericUpDown humidityScale = new NumericUpDown { Minimum = 0, Maximum = 3, Width = 55 };
    private readonly Label hint = new Label { Dock = DockStyle.Fill, Height = 56 };
    internal LanProfile Profile { get; private set; }

    internal LanDialog(LanProfile profile, Dictionary<string, LanProfile> known, bool hasSaved,
        Func<IWin32Window, string, bool, Task<string>> fetchKey)
    {
        Text = "Устройство в локальной сети";
        Font = new Font("Segoe UI", 10);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(720, 660);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        var fields = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 2 };
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(fields);
        hint.Text = "Выберите найденное устройство. Для управления понадобится его Local Key.";
        fields.Controls.Add(hint, 0, 0);
        fields.SetColumnSpan(hint, 2);
        version.Items.AddRange(new[] { "3.1", "3.2", "3.3", "3.4", "3.5" });
        version.SelectedIndex = 2;
        found.Enabled = false;
        ConnectionDialog.AddField(fields, 1, "Найденные устройства", found);
        ConnectionDialog.AddField(fields, 2, "Название", name);
        ConnectionDialog.AddField(fields, 3, "Device ID", id);
        var keyRow = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        key.Dock = DockStyle.Fill;
        key.Margin = new Padding(0, 6, 6, 0);
        var getKey = Dashboard.ButtonFor("Получить из Tuya Cloud");
        keyRow.Controls.Add(key, 0, 0);
        keyRow.Controls.Add(getKey, 1, 0);
        var showKey=new ThemeCheckBox {Text="Показать",AutoSize=true,Margin=new Padding(4,8,0,0)};showKey.CheckedChanged+=delegate {key.UseSystemPasswordChar=!showKey.Checked;};keyRow.Controls.Add(showKey,2,0);
        ConnectionDialog.AddField(fields, 4, "Local Key", keyRow);
        ConnectionDialog.AddField(fields, 5, "IPv4 устройства", host);
        ConnectionDialog.AddField(fields, 6, "Протокол Tuya", version);
        kind.Items.AddRange(new[] { "Розетка / выключатель", "LED-лента (DP 20–24)",
            "LED-лента (DP 1–5)", "Датчик температуры и влажности" });
        kind.SelectedIndex = 0;
        ConnectionDialog.AddField(fields, 7, "Тип устройства", kind);
        ConnectionDialog.AddField(fields, 8, "DP выключателя", relay);
        var relayLabel = fields.GetControlFromPosition(0, 8);
        var sensor = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        sensor.Controls.AddRange(new Control[] {
            new Label { Text = "Темп. DP", AutoSize = true }, temperature, temperatureScale,
            new Label { Text = "Влажн. DP", AutoSize = true }, humidity, humidityScale
        });
        ConnectionDialog.AddField(fields, 9, "DP и знаки после запятой", sensor);
        var sensorLabel = fields.GetControlFromPosition(0, 9);
        fields.Controls.Add(meter, 0, 10);
        fields.SetColumnSpan(meter, 2);
        Action showTypeSettings = () =>
        {
            sensor.Visible = sensorLabel.Visible = kind.SelectedIndex == 3;
            relay.Visible = relayLabel.Visible = kind.SelectedIndex != 3;
            meter.Visible = kind.SelectedIndex == 0;
        };
        kind.SelectedIndexChanged += delegate
        {
            relay.Value = kind.SelectedIndex == 1 ? 20 : 1;
            showTypeSettings();
        };
        Action<LanProfile> loadTypeSettings = settings =>
        {
            kind.SelectedIndex = settings == null ? 0 : settings.DeviceType;
            relay.Value = settings == null ? 1 : Math.Max(1, settings.SwitchDp);
            meter.Checked = settings == null || settings.Metering;
            temperature.Value = settings == null || settings.TemperatureDp == 0 ? 1 : settings.TemperatureDp;
            humidity.Value = settings == null || settings.HumidityDp == 0 ? 2 : settings.HumidityDp;
            temperatureScale.Value = settings == null || settings.TemperatureDp == 0 ? 1 : settings.TemperatureScale;
            humidityScale.Value = settings == null ? 0 : settings.HumidityScale;
            showTypeSettings();
        };
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right };
        var open = Dashboard.ButtonFor("Открыть сохранённые");
        open.Visible = hasSaved;
        open.Click += delegate { DialogResult = DialogResult.Yes; };
        var discover = Dashboard.ButtonFor("Повторить поиск");
        var save = Dashboard.ButtonFor("Сохранить и открыть", true);
        buttons.Controls.AddRange(new Control[] { open, discover, save });
        fields.Controls.Add(buttons, 0, 11);
        fields.SetColumnSpan(buttons, 2);
        AcceptButton = save;
        loadTypeSettings(profile);
        if (profile != null)
        {
            name.Text = profile.Name;
            id.Text = profile.Id;
            key.Text = profile.Key;
            host.Text = profile.Host;
            version.SelectedItem = profile.Version;
        }
        var pending = new HashSet<string>(StringComparer.Ordinal);
        Func<bool, Task> getLocalKey = async interactive =>
        {
            var deviceId = id.Text.Trim();
            if (deviceId.Length == 0)
            {
                if (interactive) hint.Text = "Выберите устройство или укажите Device ID.";
                return;
            }
            if (!pending.Add(deviceId)) return;
            var previousKey = key.Text;
            if (interactive) hint.Text = "Получаю Local Key из Tuya Cloud…";
            try
            {
                var received = await fetchKey(this, deviceId, interactive);
                if (IsDisposed || id.Text.Trim() != deviceId || key.Text != previousKey) return;
                if (received == null)
                {
                    hint.Text = "Нажмите «Получить из Tuya Cloud» для настройки проекта или введите Local Key.";
                    return;
                }
                key.Text = received;
                hint.Text = "Local Key получен. Нажмите «Сохранить и открыть».";
            }
            catch (Exception error)
            {
                if (!IsDisposed && id.Text.Trim() == deviceId && key.Text == previousKey)
                    hint.Text = error.Message;
            }
            finally { pending.Remove(deviceId); }
        };
        getKey.Click += async delegate { await getLocalKey(true); };
        Func<DiscoveredDevice, Task> selectDevice = async device =>
        {
            if (device.Id != id.Text.Trim())
            {
                LanProfile settings;
                known.TryGetValue(device.Id, out settings);
                id.Text = device.Id;
                name.Text = settings == null ? "" : settings.Name;
                key.Text = settings == null ? "" : settings.Key;
                loadTypeSettings(settings);
                version.SelectedItem = settings == null ? "3.3" : settings.Version;
            }
            host.Text = device.Host;
            if (version.Items.Contains(device.Version)) version.SelectedItem = device.Version;
            if (key.TextLength == 0)
            {
                hint.Text = "Устройство найдено. Проверяю доступ к Local Key…";
                await getLocalKey(false);
            }
            else hint.Text = "Устройство найдено. Можно сохранить подключение.";
        };
        found.SelectionChangeCommitted += async delegate
        {
            var device = found.SelectedItem as DiscoveredDevice;
            if (device != null) await selectDevice(device);
        };
        Func<Task> scan = async () =>
        {
            discover.Enabled = found.Enabled = false;
            hint.Text = "Ищу устройства Tuya в локальной сети…";
            try
            {
                var rows = await Task.Run(() => TuyaLan.Discover());
                if (IsDisposed) return;
                var devices = rows.Select(row => new DiscoveredDevice(row, known)).ToArray();
                found.Items.Clear();
                found.Items.AddRange(devices);
                hint.Text = devices.Length == 0
                    ? "Объявления Tuya не получены. Повторите поиск или введите данные вручную."
                    : "Выберите устройство из списка. Для управления понадобится Local Key.";
                var match = devices.FirstOrDefault(device => device.Id == id.Text.Trim());
                if (match == null && devices.Length == 1 && id.TextLength == 0 && key.TextLength == 0)
                    match = devices[0];
                if (match == null) return;
                found.SelectedItem = match;
                var selection = selectDevice(match);
                found.Enabled = true;
                await selection;
            }
            catch (Exception error) { if (!IsDisposed) hint.Text = error.Message; }
            finally
            {
                if (!IsDisposed)
                {
                    discover.Enabled = true;
                    found.Enabled = found.Items.Count > 0;
                }
            }
        };
        Shown += async delegate { await scan(); };
        discover.Click += async delegate { await scan(); };
        var errors=new ErrorProvider {ContainerControl=this,BlinkStyle=ErrorBlinkStyle.NeverBlink};FormClosed+=delegate {errors.Dispose();};
        save.Click += delegate
        {
            errors.Clear();if(id.Text.Trim().Length==0)errors.SetError(id,"Укажите Device ID");if(Encoding.UTF8.GetByteCount(key.Text)!=16)errors.SetError(key,"Local Key должен содержать 16 байт");if(!LanProfile.IsIPv4(host.Text.Trim()))errors.SetError(host,"Укажите IPv4, например 192.168.1.50");
            if (id.Text.Trim().Length == 0 || Encoding.UTF8.GetByteCount(key.Text) != 16 || !LanProfile.IsIPv4(host.Text.Trim()))
            {
                hint.Text = "Проверьте Device ID, Local Key (16 байт) и IPv4 (например 192.168.1.50).";
                return;
            }
            if (kind.SelectedIndex == 3 && temperature.Value == humidity.Value)
            {
                hint.Text = "Укажите разные DP для температуры и влажности.";
                return;
            }
            Profile = new LanProfile { Name = name.Text.Trim(), Id = id.Text.Trim(), Key = key.Text, Host = host.Text.Trim(),
                Version = (string)version.SelectedItem, SwitchDp = (int)relay.Value, Metering = meter.Checked,
                DeviceType = kind.SelectedIndex, TemperatureDp = (int)temperature.Value, HumidityDp = (int)humidity.Value,
                TemperatureScale = (int)temperatureScale.Value, HumidityScale = (int)humidityScale.Value };
            DialogResult = DialogResult.OK;
        };
        ConnectionDialog.GroupFields(fields,new Dictionary<int,string>{{1,"Устройство"},{4,"Доступ и сеть"},{7,"Тип и дополнительные параметры"}});
        Theme.Inputs(this);
    }

    private sealed class DiscoveredDevice
    {
        internal readonly string Id, Host, Version;
        private readonly string display;

        internal DiscoveredDevice(Data row, Dictionary<string, LanProfile> known)
        {
            Id = TuyaCloud.Str(row, "id");
            Host = TuyaCloud.Str(row, "ip");
            Version = TuyaCloud.Str(row, "version");
            LanProfile profile;
            var name = known.TryGetValue(Id, out profile) ? profile.Name : "";
            display = (string.IsNullOrEmpty(name) ? Id : name) + " · " + Host
                + (Version.Length == 0 ? "" : " · " + Version);
        }

        public override string ToString() { return display; }
    }
}
