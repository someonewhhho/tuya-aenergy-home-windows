using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal sealed class SolarView : UserControl
{
    private static readonly Uri DefaultStart = new Uri(
        "https://solar.siseli.com/");
    private static readonly string StartPath = AppStorage.FilePath("solar-start.txt");
    private static readonly string ThemePath = AppStorage.FilePath("solar-theme.txt");
    private readonly Label status;
    private readonly TableLayoutPanel layout;
    private readonly FlowLayoutPanel toolbar;
    private readonly Action<bool> setToolbarCaptions;

    internal SolarView()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(layout);
        toolbar = new RoundedToolbar { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(9, 5, 9, 5), Margin = new Padding(10, 10, 12, 6), BackColor = Theme.Surface };
        var reload = Dashboard.ButtonFor("Обновить");
        var external = Dashboard.ButtonFor("В браузере");
        external.AccessibleName = "Открыть Solar of Things в браузере";
        var theme = Dashboard.ButtonFor("Тёмная тема");
        var startSettings = Dashboard.ButtonFor("Стартовая страница");
        startSettings.AccessibleName = "Настроить стартовую страницу Solar of Things";
        var start = LoadStartPage();
        var dark = false;
        var portalLabel = Dashboard.LabelFor("Solar of Things", 10, Theme.Accent);
        portalLabel.Margin = new Padding(6, 11, 9, 0);
        toolbar.Controls.AddRange(new Control[] { portalLabel, reload, theme, startSettings, external });
        setToolbarCaptions = narrow =>
        {
            portalLabel.Text = narrow ? "SoT" : "Solar of Things";
            startSettings.Text = narrow ? "Стартовая" : "Стартовая страница";
            external.Text = narrow ? "Браузер" : "В браузере";
            reload.AutoSize = theme.AutoSize = startSettings.AutoSize = external.AutoSize = !narrow;
            if (narrow)
            {
                reload.Width = 86;
                theme.Width = 106;
                startSettings.Width = 90;
                external.Width = 80;
            }
        };
        theme.TextChanged += delegate
        {
            if (toolbar.Parent is Panel && toolbar.Parent != layout)
                CenterToolbar(toolbar.Parent, EventArgs.Empty);
        };
        layout.Controls.Add(toolbar, 0, 0);
        var content = new Panel { Dock = DockStyle.Fill, Margin = new Padding(10, 10, 12, 10) };
        layout.Controls.Add(content, 0, 1);
        status = Dashboard.LabelFor("Открываю Solar of Things…", 11, Theme.Muted);
        status.Dock = DockStyle.Top;
        status.Padding = new Padding(14);
        content.Controls.Add(status);
        var view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Background, Visible = false };
        content.Controls.Add(view);
        reload.Enabled = false;
        theme.Enabled = false;
        reload.Click += delegate
        {
            if (view.Visible) view.CoreWebView2.Reload();
            else view.CoreWebView2.Navigate(start.AbsoluteUri);
        };
        theme.Click += async delegate
        {
            theme.Enabled = false;
            try
            {
                await SetDarkMode(view.CoreWebView2, !dark);
                if (IsDisposed) return;
                dark = !dark;
                ((ThemeButton)theme).SetPrimary(dark);
                theme.Text = dark ? "Светлая тема" : "Тёмная тема";
                AppStorage.WriteText(ThemePath, dark ? "dark" : "light");
            }
            catch (Exception error)
            {
                if (!IsDisposed) MessageBox.Show(this, error.Message, "Тема Solar of Things");
            }
            finally { if (!IsDisposed) theme.Enabled = true; }
        };
        startSettings.Click += delegate
        {
            var next = ChooseStartPage(start, view.CoreWebView2 == null ? null : view.Source);
            if (next == null) return;
            start = next;
            if (view.CoreWebView2 != null) view.CoreWebView2.Navigate(start.AbsoluteUri);
        };
        external.Click += delegate { OpenBrowser(BrowserDestination(start, view.Source)); };
        bool started = false;
        VisibleChanged += async delegate
        {
            if (started || !Visible) return;
            started = true;
            try
            {
                var folder = AppStorage.FilePath("Solar");
                var environment = await CoreWebView2Environment.CreateAsync(null, folder);
                if (IsDisposed) return;
                await view.EnsureCoreWebView2Async(environment);
                if (IsDisposed) return;
                var browser = view.CoreWebView2;
                browser.Settings.AreHostObjectsAllowed = false;
                browser.Settings.IsWebMessageEnabled = false;
                browser.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs args)
                {
                    Uri target;
                    if (Uri.TryCreate(args.Uri, UriKind.Absolute, out target) && IsPortal(target)) return;
                    args.Cancel = true;
                    if (args.IsUserInitiated && target != null && target.Scheme == Uri.UriSchemeHttps) OpenBrowser(target);
                };
                browser.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs args)
                {
                    args.Handled = true;
                    Uri target;
                    if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out target) || target.Scheme != Uri.UriSchemeHttps) return;
                    if (IsPortal(target)) browser.Navigate(target.AbsoluteUri);
                    else if (args.IsUserInitiated) OpenBrowser(target);
                };
                browser.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs args)
                {
                    if (args.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                    view.Visible = args.IsSuccess;
                    status.Visible = !args.IsSuccess;
                    if (!args.IsSuccess) status.Text = "Solar of Things не загрузился. Обновите страницу или откройте её в браузере.";
                };
                if (File.Exists(ThemePath) && File.ReadAllText(ThemePath) == "dark")
                {
                    try
                    {
                        await SetDarkMode(browser, true);
                        if (IsDisposed) return;
                        dark = true;
                        ((ThemeButton)theme).SetPrimary(true);
                        theme.Text = "Светлая тема";
                    }
                    catch (System.Runtime.InteropServices.COMException) { }
                    catch (ArgumentException) { }
                }
                if (IsDisposed) return;
                reload.Enabled = true;
                theme.Enabled = true;
                browser.Navigate(start.AbsoluteUri);
            }
            catch (Exception error)
            {
                if (!IsDisposed) status.Text = "Встроенный браузер недоступен. Откройте портал в браузере. " + error.Message;
            }
        };
    }

    internal void PlaceToolbar(Panel header)
    {
        if (toolbar.Parent == (Control)header || (header == null && toolbar.Parent == layout)) return;
        if (toolbar.Parent is Panel && toolbar.Parent != layout)
            toolbar.Parent.Resize -= CenterToolbar;
        if (header == null)
        {
            setToolbarCaptions(true);
            toolbar.WrapContents = true;
            toolbar.Dock = DockStyle.Top;
            toolbar.AutoSize = true;
            toolbar.Margin = new Padding(10, 10, 12, 0);
            layout.Controls.Add(toolbar, 0, 0);
        }
        else
        {
            toolbar.AutoSize = false;
            toolbar.WrapContents = false;
            toolbar.Dock = DockStyle.None;
            toolbar.Margin = Padding.Empty;
            header.Controls.Add(toolbar);
            header.Resize += CenterToolbar;
            CenterToolbar(header, EventArgs.Empty);
        }
    }

    private void CenterToolbar(object sender, EventArgs e)
    {
        var header = (Panel)sender;
        toolbar.SuspendLayout();
        setToolbarCaptions(false);
        var size = toolbar.GetPreferredSize(Size.Empty);
        if (size.Width > header.ClientSize.Width)
        {
            setToolbarCaptions(true);
            size = toolbar.GetPreferredSize(Size.Empty);
        }
        size.Width = Math.Min(size.Width, header.ClientSize.Width);
        toolbar.Bounds = new Rectangle((header.ClientSize.Width - size.Width) / 2,
            (header.ClientSize.Height - size.Height) / 2, size.Width, size.Height);
        toolbar.ResumeLayout();
    }

    private static Task<string> SetDarkMode(CoreWebView2 browser, bool enabled)
    {
        return browser.CallDevToolsProtocolMethodAsync("Emulation.setAutoDarkModeOverride",
            enabled ? "{\"enabled\":true}" : "{\"enabled\":false}");
    }

    private static Uri LoadStartPage()
    {
        try
        {
            Uri saved;
            if (File.Exists(StartPath) && TryStartPage(File.ReadAllText(StartPath), out saved)) return saved;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return DefaultStart;
    }

    internal static bool TryStartPage(string text, out Uri uri)
    {
        return Uri.TryCreate(text.Trim(), UriKind.Absolute, out uri) && IsPortal(uri);
    }

    internal static Uri BrowserDestination(Uri start, Uri current)
    {
        if (current == null || !IsPortal(current)) return start;
        // Use the configured device page when the embedded session has returned to sign-in.
        var route = current.Fragment.Split('?')[0].TrimStart('#');
        if (route.Length == 0 || route == "/" ||
            route.StartsWith("/user/login", StringComparison.OrdinalIgnoreCase) ||
            current.AbsolutePath.StartsWith("/user/login", StringComparison.OrdinalIgnoreCase))
            return start;
        return current;
    }

    private static bool IsPortal(Uri uri)
    {
        return uri.Scheme == Uri.UriSchemeHttps && uri.Host == DefaultStart.Host && uri.IsDefaultPort && uri.UserInfo.Length == 0;
    }

    private Uri ChooseStartPage(Uri start, Uri current)
    {
        using (var dialog = new Form
        {
            Text = "Стартовая страница Solar of Things", StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            ShowInTaskbar = false, ClientSize = new Size(590, 170), BackColor = Theme.Background, ForeColor = Theme.Text,
            Font = Font, AutoScaleMode = AutoScaleMode.Dpi
        })
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1 };
            dialog.Controls.Add(layout);
            layout.Controls.Add(Dashboard.LabelFor("Адрес страницы на solar.siseli.com", 10, Theme.Muted));
            var input = new TextBox { Dock = DockStyle.Top, Text = start.AbsoluteUri };
            layout.Controls.Add(input);
            var error = Dashboard.LabelFor("", 9, Theme.Muted);
            layout.Controls.Add(error);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
            var useCurrent = Dashboard.ButtonFor("Текущая страница");
            var reset = Dashboard.ButtonFor("По умолчанию");
            var save = Dashboard.ButtonFor("Сохранить и открыть", true);
            actions.Controls.AddRange(new Control[] { useCurrent, reset, save });
            layout.Controls.Add(actions);
            useCurrent.Enabled = current != null && IsPortal(current);
            useCurrent.Click += delegate { input.Text = current.AbsoluteUri; };
            reset.Click += delegate { input.Text = DefaultStart.AbsoluteUri; };
            Uri result = null;
            save.Click += delegate
            {
                Uri candidate;
                if (!TryStartPage(input.Text, out candidate))
                {
                    error.Text = "Введите полный адрес HTTPS на solar.siseli.com.";
                    return;
                }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(StartPath));
                    var temporary = StartPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllText(temporary, candidate.AbsoluteUri);
                        if (File.Exists(StartPath)) File.Replace(temporary, StartPath, null);
                        else File.Move(temporary, StartPath);
                    }
                    finally { File.Delete(temporary); }
                }
                catch (Exception failure)
                {
                    if (!(failure is IOException || failure is UnauthorizedAccessException)) throw;
                    error.Text = "Не удалось сохранить адрес. Проверьте доступ к папке настроек.";
                    return;
                }
                result = candidate;
                dialog.DialogResult = DialogResult.OK;
            };
            Theme.Inputs(dialog);
            dialog.AcceptButton = save;
            dialog.ActiveControl = input;
            dialog.Shown += delegate { Theme.ApplyCaption(dialog.Handle); input.SelectAll(); };
            return dialog.ShowDialog(this) == DialogResult.OK ? result : null;
        }
    }

    private void OpenBrowser(Uri uri)
    {
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception error) { MessageBox.Show(this, error.Message, "Solar of Things"); }
    }
}
