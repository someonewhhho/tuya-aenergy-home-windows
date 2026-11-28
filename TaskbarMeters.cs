using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// Non-activating widget; optional native taskbar parent, without code injection.
internal sealed class TaskbarMeters : Form
{
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll",SetLastError=true)]private static extern IntPtr SetParent(IntPtr child,IntPtr parent);
    [DllImport("user32.dll")]private static extern IntPtr GetParent(IntPtr child);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]private static extern IntPtr GetWindowLongPtr(IntPtr window,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]private static extern IntPtr SetWindowLongPtr(IntPtr window,int index,IntPtr value);
    [StructLayout(LayoutKind.Sequential)]private struct NativePoint {public int X,Y;public NativePoint(int x,int y){X=x;Y=y;}}
    [DllImport("user32.dll")]private static extern IntPtr WindowFromPoint(NativePoint point);
    private bool embedded;private IntPtr taskbarParent;
    private bool embeddedCheckPending;private int paintCount;private readonly DateTime diagnosticUntil=DateTime.UtcNow.AddSeconds(30);
    private string[] renderedTexts=new string[0];
    private bool[] renderedFresh=new bool[0];
    private int[] renderedWidths=new int[0];
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window,uint command);
    private readonly Timer clock = new Timer { Interval = 1000 };

    private readonly ContextMenuStrip menu = new ContextMenuStrip();
    private string voltage = "—", watts = "—", battery = "—", direction = "";
    private string rozeVoltage = "—", rozeWatts = "—";
    private string outputWatts="—", batteryCurrent="—",batteryVoltage="—",batteryPower="—";
    private string autonomy="Автономность · ожидаю данные";
    private string chargeTime="До 100% · ожидаю данные";
    private WidgetFields fields=WidgetFields.Load();
    private DateTime inverterAt, rozeAt;
    private double? gridVoltage;
    private readonly Dictionary<string,DateTime> sampleTimes=new Dictionary<string,DateTime>();
    private Form styleWindow;
    private bool roze;
    private bool floating, dragging, dragged;
    private Point dragStart, windowStart, floatingLocation;
    private readonly string layoutPath = AppStorage.FilePath("widget-layout.txt");
    internal bool EnabledOnTaskbar = true;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000; if (!ShowInTaskbar) p.ExStyle |= 0x00000080; return p; } }
    internal TaskbarMeters(Action open)
    {
        Text = "Tuya Desk · показатели панели задач";
        AccessibleName = Text;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = Environment.GetCommandLineArgs().Length > 1 && Array.IndexOf(Environment.GetCommandLineArgs(), "--taskbar-preview") >= 0; TopMost = true;
        StartPosition = FormStartPosition.Manual; BackColor = Color.FromArgb(31,31,31);
        DoubleBuffered = true; Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 9, FontStyle.Bold);
        LoadLayout();
        if(fields.EmbeddingUnavailable)embedded=false;
        roze=fields.RozeSelected;
        ApplyStyle();
        var floatItem = menu.Items.Add("Плавающий виджет", null, delegate { SetFloating(true); });
        var dockItem = menu.Items.Add("Вернуть на панель задач", null, delegate { SetFloating(false); });
        menu.Opening += delegate {floatItem.Visible=!floating;dockItem.Visible=floating;};
        menu.Closed+=delegate {if(!IsDisposed)BeginInvoke(new Action(PlaceStrip));};
        menu.Items.Add("Переключить InvLoc / Roze", null, delegate { SwitchSource(); });
        AddFieldMenu("Показатели InvLoc",new[]{"Напряжение города","Мощность из города","Выход инвертора","Заряд батареи и направление","Ток батареи","Напряжение батареи","Автономность","Время до полного заряда","Выход аккумулятора ≈ Вт"},false);
        AddFieldMenu("Показатели Roze",new[]{"Напряжение","Мощность"},true);
        menu.Items.Add("Стандартный состав",null,delegate {fields.InvMask=459;fields.RozeMask=3;SaveFields();});
        menu.Items.Add("Настройки приложения",null,delegate {if(SettingsRequested!=null)SettingsRequested("Функции");});
        menu.Items.Add("Оформление виджета",null,delegate {if(SettingsRequested!=null)SettingsRequested("Виджет");else EditStyle();});
        menu.Items.Add("Открыть приложение", null, delegate { open(); });
        menu.Items.Add("Скрыть виджеты", null, delegate { EnabledOnTaskbar = false; Hide(); });
        ContextMenuStrip = menu;
        MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            dragged = false;
            if (!floating) return;
            dragging = true; dragStart = Cursor.Position; windowStart = Location; Capture = true;
        };
        MouseMove += delegate
        {
            if (!dragging) return;
            var cursor = Cursor.Position;
            if (!dragged && Math.Abs(cursor.X - dragStart.X) < SystemInformation.DragSize.Width / 2 && Math.Abs(cursor.Y - dragStart.Y) < SystemInformation.DragSize.Height / 2) return;
            dragged = true;
            Location = ClampLocation(new Point(windowStart.X + cursor.X - dragStart.X, windowStart.Y + cursor.Y - dragStart.Y), Size);
            floatingLocation = Location;
        };
        MouseUp += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            dragging = false; Capture = false;
            if (dragged) SaveLayout();
        };
        MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left && !dragged) SwitchSource(); };
        clock.Tick += delegate { RefreshVisual(false); };
        clock.Start(); PlaceStrip(); UpdateTip();
    }
    private void SwitchSource() { roze = !roze;fields.RozeSelected=roze;SaveFields(); }
    private void AddFieldMenu(string title,string[] names,bool sourceRoze)
    {
        var group=new ToolStripMenuItem(title);menu.Items.Add(group);
        for(int i=0;i<names.Length;i++)
        {
            int bit=1<<i;var item=new ToolStripMenuItem(names[i]);group.DropDownItems.Add(item);
            item.Click+=delegate {
                int mask=sourceRoze?fields.RozeMask:fields.InvMask;
                int next=mask^bit;if(next==0)return;
                if(sourceRoze)fields.RozeMask=next;else fields.InvMask=next;
                SaveFields();
            };
            group.DropDownOpening+=delegate {int mask=sourceRoze?fields.RozeMask:fields.InvMask;item.Checked=(mask&bit)!=0;item.Enabled=mask!=bit;};
        }
    }
    private void SaveFields()
    {
        try{fields.Save();}
        catch(Exception error){if(!(error is IOException || error is UnauthorizedAccessException))throw;MessageBox.Show("Не удалось сохранить состав виджета: "+error.Message,"Tuya Desk");}
        RefreshVisual(true);
    }
    private void SetEmbedded(bool enabled)
    {
        if(!enabled)DetachTaskbar();embedded=enabled;floating=false;Opacity=1;SaveLayout();
        if(!menu.Visible)PlaceStrip();Invalidate();
    }
    private bool AttachTaskbar(IntPtr taskbar)
    {
        if(GetParent(Handle)==taskbar){taskbarParent=taskbar;return true;}
        long style=GetWindowLongPtr(Handle,-16).ToInt64();
        SetWindowLongPtr(Handle,-16,new IntPtr((style|0x40000000L)&~unchecked((long)0x80000000L)));
        SetParent(Handle,taskbar);
        if(GetParent(Handle)!=taskbar){SetWindowLongPtr(Handle,-16,new IntPtr(style));return false;}
        taskbarParent=taskbar;SetWindowLongPtr(Handle,-20,new IntPtr(GetWindowLongPtr(Handle,-20).ToInt64()|0x80000L));Invalidate();return true;
    }
    private void DetachTaskbar()
    {
        if(!IsHandleCreated){taskbarParent=IntPtr.Zero;return;}
        if(taskbarParent!=IntPtr.Zero){long style=GetWindowLongPtr(Handle,-16).ToInt64();SetWindowLongPtr(Handle,-16,new IntPtr((style&~0x40000000L)|0x80000000L));SetParent(Handle,IntPtr.Zero);SetWindowLongPtr(Handle,-8,IntPtr.Zero);SetWindowLongPtr(Handle,-20,new IntPtr(GetWindowLongPtr(Handle,-20).ToInt64()&~0x80000L));taskbarParent=IntPtr.Zero;}
    }
    private void SetFloating(bool enabled)
    {
        bool wasEmbedded=embedded;if(embedded){DetachTaskbar();embedded=false;}
        if (floating == enabled&&!wasEmbedded) return;
        if (floating) floatingLocation = Location;
        else if (floatingLocation == Point.Empty) floatingLocation = new Point(Left, Top - 60);
        floating = enabled;Opacity=floating?fields.OpacityPercent/100.0:1; PlaceStrip(); UpdateTip(); SaveLayout(); Invalidate();
    }
    private static Point ClampLocation(Point point, Size size)
    {
        var area = Screen.FromPoint(point).WorkingArea;
        return new Point(Math.Max(area.Left, Math.Min(point.X, area.Right - size.Width)), Math.Max(area.Top, Math.Min(point.Y, area.Bottom - size.Height)));
    }
    private void LoadLayout()
    {
        try
        {
            if (!System.IO.File.Exists(layoutPath)) return;
            var lines = System.IO.File.ReadAllLines(layoutPath); int x, y; bool mode;
            if (lines.Length >= 3 && bool.TryParse(lines[0], out mode) && int.TryParse(lines[1], out x) && int.TryParse(lines[2], out y))
            { floating = mode; floatingLocation = new Point(x, y);embedded=false; }
        }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    private void SaveLayout()
    {
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(layoutPath));
            AppStorage.WriteText(layoutPath, string.Join(Environment.NewLine, new[] { floating.ToString(), floatingLocation.X.ToString(), floatingLocation.Y.ToString(),embedded.ToString() }));
        }
        catch (System.IO.IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    internal void UpdateInverter(InverterCards cards, DateTime at)
    {
        double grid;gridVoltage=double.TryParse(cards.Values[0].Split(' ')[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.CurrentCulture,out grid)?(double?)grid:null;
        voltage = cards.Values[0]; watts = cards.Values[1]; battery = cards.Values[3];
        outputWatts=cards.Values[2];batteryCurrent=cards.Values[4];batteryVoltage=cards.Values[5];batteryPower=cards.Values[6];
        direction = cards.Labels[4] == "Ток заряда" ? "↑" : cards.Labels[4] == "Ток разряда" ? "↓" : cards.Labels[4] == "Заряд / разряд" ? "↕" : "";
        inverterAt = at; RefreshVisual(false);
    }
    internal void UpdateRoze(string volts, string power) { rozeVoltage = volts; rozeWatts = power; rozeAt = DateTime.UtcNow; RefreshVisual(false); }
    internal void UpdateAutonomy(string value){autonomy=value;RefreshVisual(false);}
    internal void UpdateChargeTime(string value){chargeTime=value;RefreshVisual(false);}
    internal void UpdateSampleTime(string command,DateTime at){sampleTimes[command]=at;}
    internal void ApplyFeatures(){clock.Enabled=AppFeatures.Current.Widget;if(!AppFeatures.Current.Widget)Hide();else PlaceStrip();}
    private void UpdateTip()
    {
        if(menu.Visible)return;
        AccessibleDescription = (roze ? "Roze " + rozeVoltage + " " + rozeWatts : "InvLoc " + voltage + " " + watts + " батарея " + battery + " " + direction+" · "+autonomy+" · "+chargeTime);
    }
    private void PlaceStrip()
    {
        if(menu.Visible)return;
        if (!EnabledOnTaskbar || !AppFeatures.Current.Widget) { Hide(); return; }
        int width = 0;
        if(renderedWidths.Length==0){foreach(var field in FieldTexts())width+=FieldWidth(field);}else width=renderedWidths.Sum();
        if (floating)
        {
            DetachTaskbar();
            var size = new Size(width, (int)(36 * DeviceScale()));
            if (!dragging) PlaceWithoutActivation(new Rectangle(ClampLocation(floatingLocation, size), size));
            if (!Visible) Show();
            return;
        }
        var taskbar = FindWindow("Shell_TrayWnd", null); NativeRect r;
        if (taskbar == IntPtr.Zero || !IsWindowVisible(taskbar) || !GetWindowRect(taskbar, out r) || r.Bottom-r.Top > 100 || r.Top < Screen.PrimaryScreen.Bounds.Top + Screen.PrimaryScreen.Bounds.Height/2)
        { Hide(); return; }
        if (!EnabledOnTaskbar) { Hide(); return; }
        // Anchor to the notification area, including its hidden-icons arrow.
        NativeRect trayRect;
        var notificationArea = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        if (notificationArea == IntPtr.Zero || !GetWindowRect(notificationArea, out trayRect)) { Hide(); return; }
        int left=Math.Max(r.Left,trayRect.Left-width-(int)(4*DeviceScale()));
        if(embedded){
            if(!AttachTaskbar(taskbar)){embedded=false;DetachTaskbar();SaveLayout();}
            else {
                NativeRect actual;var desired=new Rectangle(left,r.Top+2,width,r.Bottom-r.Top-4);
                if(!GetWindowRect(Handle,out actual)||actual.Left!=desired.Left||actual.Top!=desired.Top||actual.Right-actual.Left!=width||actual.Bottom-actual.Top!=desired.Height)
                    SetWindowPos(Handle,IntPtr.Zero,left-r.Left,2,width,desired.Height,0x0010|0x0040);
                if(!Visible)Show();
                if(!embeddedCheckPending){embeddedCheckPending=true;BeginInvoke(new Action(delegate {
                    embeddedCheckPending=false;if(IsDisposed||!embedded||menu.Visible)return;
                    NativeRect visibleBounds;bool visible=GetWindowRect(Handle,out visibleBounds)&&IsWindowVisible(Handle);
                    if(visible){var hit=WindowFromPoint(new NativePoint((visibleBounds.Left+visibleBounds.Right)/2,(visibleBounds.Top+visibleBounds.Bottom)/2));visible=hit==Handle;}
                    if(visible)visible=HasVisibleText(visibleBounds);
                    if(!visible){DetachTaskbar();embedded=false;fields.EmbeddingUnavailable=true;fields.Save();SaveLayout();PlaceStrip();Invalidate();Update();}
                }));}
                return;
            }
        }
        DetachTaskbar();
        PlaceWithoutActivation(new Rectangle(left,r.Top+2,width,r.Bottom-r.Top-4));
        if (!Visible) Show();
    }
    private bool HasVisibleText(NativeRect rect)
    {
        int width=rect.Right-rect.Left,height=rect.Bottom-rect.Top;if(width<1||height<1||width>4000||height>200)return false;
        using(var image=new Bitmap(width,height)){
            using(var g=Graphics.FromImage(image))g.CopyFromScreen(rect.Left,rect.Top,0,0,image.Size);
            int bright=0;for(int y=2;y<height-2;y+=2)for(int x=2;x<width-2;x+=2){var c=image.GetPixel(x,y);if(c.G>100&&c.B>100&&++bright>=8)return true;}
        }return false;
    }
    private void PlaceWithoutActivation(Rectangle bounds)
    {
        if(!IsHandleCreated){Bounds=bounds;return;}
        // Keep above Explorer without activating: TopMost's managed setter can
        // steal focus, while NOZORDER alone lets Explorer cover the strip.
        const uint noActivate=0x0010,noOwnerZOrder=0x0200,noMoveOrSize=0x0003;
        uint flags=noActivate|noOwnerZOrder;
        if(Bounds==bounds){
            // Leave the compositor alone when the strip is already above Explorer.
            var taskbar=FindWindow("Shell_TrayWnd",null);var preceding=taskbar;
            for(int i=0;i<256&&preceding!=IntPtr.Zero;i++){preceding=GetWindow(preceding,3);if(preceding==Handle)return;}
            flags|=noMoveOrSize;
        }
        SetWindowPos(Handle,new IntPtr(-1),bounds.X,bounds.Y,bounds.Width,bounds.Height,flags);
    }
    protected override void OnHandleDestroyed(EventArgs e){taskbarParent=IntPtr.Zero;base.OnHandleDestroyed(e);}
    private float DeviceScale() { using (var g = CreateGraphics()) return g.DpiX / 96f; }
    private DateTime FieldTime(int field, bool combined = true)
    {
        if(roze)return rozeAt;
        if(field==2&&fields.CombineOutput&&combined){
            int state=GridState();if(state<0)return default(DateTime);
            DateTime gridAt=sampleTimes["HGRID"],powerAt=FieldTime(state==0?8:2,false);
            return powerAt==default(DateTime)?powerAt:gridAt<powerAt?gridAt:powerAt;
        }
        if(field==6){DateTime direct;if(sampleTimes.TryGetValue("JBMS",out direct)&&DateTime.UtcNow-direct<TimeSpan.FromSeconds(15)){if(direction=="↓")return direct;DateTime output;if(sampleTimes.TryGetValue("HOP",out output))return output<direct?output:direct;return default(DateTime);}DateTime oldest=DateTime.MaxValue;foreach(var command in new[]{"HGRID","HOP","HBAT"}){DateTime at;if(!sampleTimes.TryGetValue(command,out at))return default(DateTime);if(at<oldest)oldest=at;}return oldest;}
        string source=field<2?"HGRID":field==2?"HOP":"HBAT";DateTime value;return sampleTimes.TryGetValue(source,out value)?value:default(DateTime);
    }
    private DateTime OldestSelected()
    {
        DateTime oldest=DateTime.MaxValue;int mask=roze?fields.RozeMask:fields.InvMask;
        foreach(int i in SelectedFields()){var at=FieldTime(i);if(at<oldest)oldest=at;}
        return oldest==DateTime.MaxValue?default(DateTime):oldest;
    }
    private void ApplyStyle()
    {
        var previous=Font;Font=new Font("Consolas",fields.FontSize,fields.Bold?FontStyle.Bold:FontStyle.Regular);if(previous!=null)previous.Dispose();
        Opacity=floating?fields.OpacityPercent/100.0:1;RefreshVisual(true);
    }
    internal Action<string> SettingsRequested;
    internal void EditStyle(IWin32Window owner=null)
    {
        if(styleWindow!=null && !styleWindow.IsDisposed){if(owner is SettingsWindow)Dashboard.ShowToolWindow(styleWindow,owner);else styleWindow.Activate();return;}
        var form=new Form {Text="Оформление виджета",ClientSize=new Size(610,620),BackColor=Theme.Background,ForeColor=Theme.Text,Font=new Font("Segoe UI",10),Padding=new Padding(18),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false};styleWindow=form;
        var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=10};root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,65));root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));
        var size=new NumericUpDown {Minimum=8,Maximum=16,Value=(decimal)fields.FontSize};var opacity=new NumericUpDown {Minimum=30,Maximum=100,Value=fields.OpacityPercent};var spacing=new NumericUpDown {Minimum=4,Maximum=20,Value=fields.Spacing};
        var numbers=new[]{size,opacity,spacing};var captions=new[]{"Размер шрифта","Непрозрачность плавающего окна, %","Отступы между показателями"};
        for(int i=0;i<3;i++){root.Controls.Add(Dashboard.LabelFor(captions[i],9,Theme.Text),0,i);root.Controls.Add(numbers[i],1,i);}
        var bold=new ThemeCheckBox {Text="Полужирный шрифт",Checked=fields.Bold,AutoSize=true};var age=new ThemeCheckBox {Text="Показывать возраст данных",Checked=fields.ShowAge,AutoSize=true};root.Controls.Add(bold,0,3);root.SetColumnSpan(bold,2);root.Controls.Add(age,0,4);root.SetColumnSpan(age,2);
        int color=fields.TextArgb,accent=fields.AccentArgb;var colors=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Fill};
        var textColor=Dashboard.ButtonFor("Цвет текста");var accentColor=Dashboard.ButtonFor("Цвет акцента");
        textColor.Click+=delegate {using(var dialog=new ColorDialog {Color=Color.FromArgb(color)})if(dialog.ShowDialog(form)==DialogResult.OK)color=dialog.Color.ToArgb();};
        accentColor.Click+=delegate {using(var dialog=new ColorDialog {Color=Color.FromArgb(accent)})if(dialog.ShowDialog(form)==DialogResult.OK)accent=dialog.Color.ToArgb();};
        var labels=Dashboard.ButtonFor("Показатели и предпросмотр");colors.Controls.Add(labels);colors.Controls.Add(textColor);colors.Controls.Add(accentColor);root.Controls.Add(colors,0,5);root.SetColumnSpan(colors,2);
        var hint=Dashboard.LabelFor("Состав, порядок и подписи — в окне «Показатели и предпросмотр».",9,Theme.Muted);
        root.Controls.Add(hint,0,6);root.SetColumnSpan(hint,2);
        var save=Dashboard.ButtonFor("Применить");save.Click+=delegate {fields.FontSize=(float)size.Value;fields.OpacityPercent=(int)opacity.Value;fields.Spacing=(int)spacing.Value;fields.Bold=bold.Checked;fields.ShowAge=age.Checked;fields.TextArgb=color;fields.AccentArgb=accent;SaveFields();ApplyStyle();form.Close();};root.Controls.Add(save,0,9);
        var pages=new Panel {Dock=DockStyle.Fill};var navigation=new FlowLayoutPanel {Dock=DockStyle.Top,Height=44,WrapContents=false};
        var appearanceTab=new Panel {Dock=DockStyle.Fill};var fieldsTab=new Panel {Dock=DockStyle.Fill,Visible=false};
        var appearanceButton=(ThemeButton)Dashboard.ButtonFor("Оформление",true);var fieldsButton=(ThemeButton)Dashboard.ButtonFor("Показатели и предпросмотр");navigation.Controls.Add(appearanceButton);navigation.Controls.Add(fieldsButton);
        appearanceTab.Controls.Add(root);pages.Controls.Add(appearanceTab);pages.Controls.Add(fieldsTab);
        bool editing=false;
        Action showAppearance=delegate {appearanceTab.Show();fieldsTab.Hide();appearanceButton.SetPrimary(true);fieldsButton.SetPrimary(false);};
        Action openFields=delegate {if(!editing){editing=true;EditLabels(form,fieldsTab,delegate {editing=false;showAppearance();});}appearanceTab.Hide();fieldsTab.Show();fieldsTab.BringToFront();appearanceButton.SetPrimary(false);fieldsButton.SetPrimary(true);};
        labels.Click+=delegate {openFields();};fieldsButton.Click+=delegate {openFields();};appearanceButton.Click+=delegate {showAppearance();};
        form.Controls.Add(pages);form.Controls.Add(navigation);Theme.Inputs(form);form.Shown+=delegate {Theme.ApplyCaption(form.Handle);};form.FormClosed+=delegate {styleWindow=null;};Dashboard.ShowToolWindow(form,owner??this);
    }
    internal static int RenderFieldsPreview(string path){using(var widget=new TaskbarMeters(delegate {})){widget.EditLabels(null,null,null,path);}return 0;}
    internal static int EmbeddingSelfTest()
    {
        using(var widget=new TaskbarMeters(delegate {})){
            widget.clock.Stop();widget.Hide();widget.EnabledOnTaskbar=false;
            var taskbar=FindWindow("Shell_TrayWnd",null);if(taskbar==IntPtr.Zero)return 1;
            if(!widget.AttachTaskbar(taskbar)||GetParent(widget.Handle)!=taskbar)return 2;
            if((GetWindowLongPtr(widget.Handle,-16).ToInt64()&0x40000000L)==0)return 3;
            widget.DetachTaskbar();if(GetParent(widget.Handle)!=IntPtr.Zero)return 4;
            if((GetWindowLongPtr(widget.Handle,-16).ToInt64()&0x40000000L)!=0)return 5;
        }return 0;
    }
    internal static int LabelsSelfTest()
    {
        using(var widget=new TaskbarMeters(delegate {})){
            if(widget.menu.Items.Cast<ToolStripItem>().Any(item=>item.Text.Contains("Встроить")||item.Text.Contains("Встраивание")))return 27;
            widget.roze=false;widget.fields.InvMask=259;widget.fields.InvOrder=new[]{8,1,8,-1,100};widget.fields.InvNames=new string[9];widget.fields.InvNames[8]="Батарея";
            if(!widget.SelectedFields().SequenceEqual(new[]{8,1,0}))return 10;
            widget.batteryPower="208 Вт";if(widget.FieldTexts()[0]!="Батарея: 208 Вт")return 11;
            widget.fields.InvNames[6]="Осталось";widget.autonomy="Автономность ≈ 5 ч 20 мин";if(widget.FieldCaption(6,"")!="Осталось: ≈ 5 ч 20 мин")return 12;
            widget.fields.InvNames[7]="Зарядится";widget.chargeTime="До 100% ≈ 2 ч 0 мин";if(widget.FieldCaption(7,"")!="Зарядится: ≈ 2 ч 0 мин")return 13;
            widget.fields.InvNames[7]="";widget.chargeTime="До 100% · нет заряда";if(widget.FieldCaption(7,"")!="нет заряда")return 14;
            widget.fields.InvNames=null;if(widget.FieldCaption(6,"исходный вид")!="исходный вид")return 15;
            if(DefaultFieldName(0,1)!="Вх"||DefaultFieldName(0,2)!="Вых"||DefaultFieldName(0,6)!="≈"||DefaultFieldName(0,7)!="До 100%"||DefaultFieldName(1,1)!="⚡")return 16;
            widget.fields.InvMask=2;widget.fields.ShowAge=false;widget.fields.InvOrder=null;
            widget.watts="1234 Вт";widget.RefreshVisual(true);int wide=widget.renderedWidths[0];
            widget.watts="1 Вт";widget.RefreshVisual(false);if(widget.renderedWidths[0]>=wide||widget.renderedTexts[0]!="Вх 1 Вт")return 17;
            if(StableWidth(100,92,24)!=100||StableWidth(200,90,24)!=90||StableWidth(100,110,24)!=110)return 26;
            widget.sampleTimes["HGRID"]=DateTime.UtcNow;widget.RefreshVisual(false);if(!widget.renderedFresh[0])return 18;
            widget.sampleTimes["HGRID"]=DateTime.UtcNow.AddMinutes(-2);widget.RefreshVisual(false);if(widget.renderedFresh[0])return 19;
            widget.fields.CombineOutput=true;widget.fields.InvMask=260;widget.outputWatts="200 Вт";widget.batteryPower="250 Вт";widget.gridVoltage=230;widget.sampleTimes["HGRID"]=DateTime.UtcNow;widget.sampleTimes["HOP"]=DateTime.UtcNow;widget.sampleTimes["HBAT"]=DateTime.UtcNow;
            if(widget.CombinedOutput()!="Вых 200 Вт"||!widget.SelectedFields().SequenceEqual(new[]{2}))return 20;
            widget.gridVoltage=0;if(widget.CombinedOutput()!="АКБ вых ≈ 250 Вт")return 21;
            widget.fields.InvNames=new string[9];widget.fields.InvNames[2]="Нагрузка";widget.fields.InvNames[8]="Батарея";
            if(widget.CombinedOutput()!="Батарея: 250 Вт")return 23;widget.gridVoltage=230;if(widget.CombinedOutput()!="Нагрузка: 200 Вт")return 24;
            widget.fields.InvNames[2]="";if(widget.CombinedOutput()!="200 Вт")return 25;
            widget.sampleTimes["HGRID"]=DateTime.UtcNow.AddMinutes(-1);if(widget.GridState()!=-1||widget.FieldTime(2)!=default(DateTime))return 22;

        }return 0;
    }
    private IEnumerable<int> SelectedFields()
    {
        int count=roze?2:9,mask=roze?fields.RozeMask:fields.InvMask;
        var order=roze?fields.RozeOrder:fields.InvOrder;
        return (order??new int[0]).Concat(Enumerable.Range(0,count)).Where(i=>i>=0&&i<count).Distinct().Where(i=>(mask&(1<<i))!=0).Where(i=>roze||!fields.CombineOutput||(mask&4)==0||i!=8);
    }
    private int GridState()
    {
        DateTime at;if(!gridVoltage.HasValue||!sampleTimes.TryGetValue("HGRID",out at)||DateTime.UtcNow-at>TimeSpan.FromSeconds(30))return -1;
        return gridVoltage.Value==0?0:gridVoltage.Value>0?1:-1;
    }
    private string CombinedOutput()
    {
        int state=GridState();if(state<0)return "Выход — · город неизвестен";
        int index=state==0?8:2;string name=fields.InvNames!=null&&fields.InvNames.Length>index&&fields.InvNames[index]!=null?fields.InvNames[index]:DefaultFieldName(0,index);
        return (name.Length==0?"":name+(name==DefaultFieldName(0,index)?" ":": "))+(state==0?batteryPower:outputWatts);
    }
    private string FieldCaption(int index,string fallback)
    {
        if(!roze&&index==2&&fields.CombineOutput)return CombinedOutput();
        var names=roze?fields.RozeNames:fields.InvNames;
        if(names==null||index>=names.Length||names[index]==null)return fallback;
        var raw=roze?new[]{rozeVoltage,rozeWatts}:new[]{voltage,watts,outputWatts,battery+" "+direction,batteryCurrent+" "+direction,batteryVoltage,WithoutCaption(autonomy,"Автономность"),WithoutCaption(WithoutCaption(chargeTime,"До 100%"),"Батарея"),batteryPower};
        return (names[index].Length==0?"":names[index]+": ")+raw[index];
    }
    private static string WithoutCaption(string text,string caption)
    {
        return text.StartsWith(caption,StringComparison.Ordinal)?text.Substring(caption.Length).TrimStart(' ','·'):text;
    }
    private static string DefaultFieldName(int source,int index)
    {
        return source==1?new[]{"ϟ","⚡"}[index]:new[]{"ϟ","Вх","Вых","▰","АКБ","АКБ","≈","До 100%","АКБ вых ≈"}[index];
    }
    private void EditLabels(IWin32Window owner,Control embedded=null,Action saved=null,string previewPath=null)
    {
        var form=new Form {Text="Показатели виджета",ClientSize=new Size(760,540),BackColor=Theme.Background,ForeColor=Theme.Text,Font=new Font("Segoe UI",10),StartPosition=FormStartPosition.CenterParent};
        {
            var grid=new DataGridView {Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BackgroundColor=Theme.Surface,DefaultCellStyle=new DataGridViewCellStyle {BackColor=Theme.Surface,ForeColor=Theme.Text},EnableHeadersVisualStyles=false,EditMode=DataGridViewEditMode.EditOnEnter,SelectionMode=DataGridViewSelectionMode.CellSelect,MultiSelect=false};
            grid.BorderStyle=BorderStyle.None;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor=Theme.Raised;grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle {BackColor=Theme.Raised,ForeColor=Theme.Muted,SelectionBackColor=Theme.Raised,SelectionForeColor=Theme.Text};
            grid.DefaultCellStyle.SelectionBackColor=Theme.Raised;grid.DefaultCellStyle.SelectionForeColor=Theme.Accent;
            grid.RowsDefaultCellStyle.SelectionBackColor=Theme.Raised;grid.RowsDefaultCellStyle.SelectionForeColor=Theme.Accent;
            grid.CellPainting+=delegate(object sender,DataGridViewCellPaintingEventArgs e){
                if(e.RowIndex<0||e.ColumnIndex!=2)return;
                using(var brush=new SolidBrush(Theme.Surface))e.Graphics.FillRectangle(brush,e.CellBounds);
                var mark=new Rectangle(e.CellBounds.X+(e.CellBounds.Width-12)/2,e.CellBounds.Y+(e.CellBounds.Height-12)/2,12,12);
                bool selected=Convert.ToBoolean(e.Value);using(var brush=new SolidBrush(selected?Theme.Accent:Theme.Raised))e.Graphics.FillRectangle(brush,mark);
                if(selected)using(var pen=new Pen(Theme.Background,1.5f))e.Graphics.DrawLines(pen,new[]{new Point(mark.X+2,mark.Y+6),new Point(mark.X+5,mark.Y+9),new Point(mark.X+10,mark.Y+3)});
                using(var pen=new Pen(Theme.Raised))e.Graphics.DrawLine(pen,e.CellBounds.Left,e.CellBounds.Bottom-1,e.CellBounds.Right,e.CellBounds.Bottom-1);e.Handled=true;
            };
            grid.RowTemplate.Height=28;grid.ColumnHeadersHeight=30;grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.EditingControlShowing+=delegate(object sender,DataGridViewEditingControlShowingEventArgs e){e.Control.BackColor=Theme.Raised;e.Control.ForeColor=Theme.Text;var text=e.Control as TextBox;if(text!=null)text.BorderStyle=BorderStyle.None;};
            grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Параметр",ReadOnly=true,FillWeight=150});
            grid.Columns.Add(new DataGridViewTextBoxColumn {HeaderText="Название (пусто — без подписи)",FillWeight=170});
            grid.Columns.Add(new DataGridViewCheckBoxColumn {HeaderText="Показывать",FillWeight=60});
            grid.CurrentCellDirtyStateChanged+=delegate {if(grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            grid.CellClick+=delegate(object sender,DataGridViewCellEventArgs e){if(e.RowIndex>=0 && e.ColumnIndex>0){grid.CurrentCell=grid[e.ColumnIndex,e.RowIndex];grid.BeginEdit(false);}};
            foreach(DataGridViewColumn column in grid.Columns)column.SortMode=DataGridViewColumnSortMode.NotSortable;
            string[] defaults={"Город · напряжение","Город · мощность","Выход инвертора","Заряд АКБ","Ток АКБ","Напряжение АКБ","Автономность","До полного заряда","Выход АКБ ≈"};
            for(int source=0;source<2;source++)
            {
                int count=source==0?9:2;var names=source==0?fields.InvNames:fields.RozeNames;var order=source==0?fields.InvOrder:fields.RozeOrder;
                var normalized=(order??new int[0]).Concat(Enumerable.Range(0,count)).Where(i=>i>=0&&i<count).Distinct().ToList();
                foreach(int i in normalized){string label=source==0?defaults[i]:i==0?"Roze · напряжение":"Roze · мощность";int row=grid.Rows.Add(label,names!=null&&i<names.Length&&names[i]!=null?names[i]:DefaultFieldName(source,i),((source==0?fields.InvMask:fields.RozeMask)&(1<<i))!=0);grid.Rows[row].Tag=new[]{source,i};}
            }
            var combined=new ThemeCheckBox {Dock=DockStyle.Bottom,Height=36,Text="Объединять выход инвертора и АКБ по наличию города",Checked=fields.CombineOutput,AutoSize=false,ForeColor=Theme.Text};
            var actions=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=48,WrapContents=false};
            var save=Dashboard.ButtonFor("Сохранить");var reset=Dashboard.ButtonFor("По умолчанию");var up=Dashboard.ButtonFor("Выше");var down=Dashboard.ButtonFor("Ниже");
            actions.Controls.AddRange(new Control[]{up,down,reset,save});
            Action<int> move=delta=>{
                grid.EndEdit();if(grid.CurrentCell==null)return;int index=grid.CurrentCell.RowIndex,target=index+delta;
                if(target<0||target>=grid.Rows.Count)return;
                var row=grid.Rows[index];if(((int[])row.Tag)[0]!=((int[])grid.Rows[target].Tag)[0])return;
                grid.Rows.RemoveAt(index);grid.Rows.Insert(target,row);

                grid.CurrentCell=row.Cells[1];
            };
            up.Click+=delegate {move(-1);};down.Click+=delegate {move(1);};
            reset.Click+=delegate {
                grid.EndEdit();combined.Checked=false;var rows=grid.Rows.Cast<DataGridViewRow>().OrderBy(row=>((int[])row.Tag)[0]).ThenBy(row=>((int[])row.Tag)[1]).ToArray();
                grid.Rows.Clear();foreach(var row in rows){row.Cells[1].Value=DefaultFieldName(((int[])row.Tag)[0],((int[])row.Tag)[1]);row.Cells[2].Value=((((int[])row.Tag)[0]==0?459:3)&(1<<((int[])row.Tag)[1]))!=0;grid.Rows.Add(row);}
            };
            save.Click+=delegate {
                grid.EndEdit();var inv=new List<Tuple<int,int>>();var rozeOrder=new List<Tuple<int,int>>();var invNames=new string[9];var rozeNames=new string[2];int invMask=0,rozeMask=0,position=0;
                foreach(DataGridViewRow row in grid.Rows){position++;var tag=(int[])row.Tag;if(Convert.ToBoolean(row.Cells[2].Value)){if(tag[0]==0)invMask|=1<<tag[1];else rozeMask|=1<<tag[1];}string name=(Convert.ToString(row.Cells[1].Value)??"").Trim();if(name.Length>40){MessageBox.Show(form,"Название — до 40 символов.");return;}if(name==DefaultFieldName(tag[0],tag[1]))name=null;if(tag[0]==0){invNames[tag[1]]=name;inv.Add(Tuple.Create(position,tag[1]));}else{rozeNames[tag[1]]=name;rozeOrder.Add(Tuple.Create(position,tag[1]));}}
                fields.CombineOutput=combined.Checked;fields.InvMask=combined.Checked?invMask|4:invMask;fields.RozeMask=rozeMask;
                fields.InvOrder=inv.OrderBy(x=>x.Item1).ThenBy(x=>x.Item2).Select(x=>x.Item2).ToArray();fields.RozeOrder=rozeOrder.OrderBy(x=>x.Item1).ThenBy(x=>x.Item2).Select(x=>x.Item2).ToArray();fields.InvNames=invNames;fields.RozeNames=rozeNames;
                try{SaveFields();PlaceStrip();Invalidate();form.Close();}catch(Exception error){MessageBox.Show(form,error.Message,"Не удалось сохранить");}
            };
            var preview=new Label {Dock=DockStyle.Bottom,Height=96,Padding=new Padding(10),BackColor=Theme.Surface,ForeColor=Theme.Accent,Font=new Font("Consolas",10,FontStyle.Bold),AutoEllipsis=true,AccessibleName="Предпросмотр виджета"};
            var values=new[]{"214 В","817 Вт","216 Вт","92% ↑","10,28 А ↑","54,13 В","4 ч 20 мин","45 мин","208 Вт"};
            Action updatePreview=delegate {
                var lines=new List<string>();
                for(int source=0;source<2;source++){
                    var parts=new List<string>();
                    foreach(DataGridViewRow row in grid.Rows){var tag=(int[])row.Tag;if(tag[0]!=source||(!Convert.ToBoolean(row.Cells[2].Value)&&!(combined.Checked&&source==0&&tag[1]==2))||(combined.Checked&&source==0&&tag[1]==8))continue;var name=Convert.ToString(row.Cells[1].Value);parts.Add((string.IsNullOrEmpty(name)?"":name+" ")+(source==0?values[tag[1]]:tag[1]==0?"231 В":"156 Вт"));}
                    lines.Add((source==0?"InvLoc: ":"Roze: ")+(parts.Count==0?"Нет выбранных показателей":string.Join("  |  ",parts)));
                }
                preview.Text="Пример отображения (условные значения)\n"+string.Join("\n",lines);
            };
            combined.CheckedChanged+=delegate {updatePreview();};
            grid.CellValueChanged+=delegate {updatePreview();};grid.RowsAdded+=delegate {updatePreview();};grid.RowsRemoved+=delegate {updatePreview();};
            up.Click+=delegate {updatePreview();};down.Click+=delegate {updatePreview();};reset.Click+=delegate {updatePreview();};
            form.Controls.Add(grid);form.Controls.Add(combined);form.Controls.Add(preview);form.Controls.Add(actions);Theme.Inputs(form);updatePreview();
            form.Shown+=delegate {Theme.ApplyCaption(form.Handle);};
            form.FormClosed+=delegate {preview.Font.Dispose();if(saved!=null)saved();};
            if(previewPath!=null){form.FormBorderStyle=FormBorderStyle.None;form.CreateControl();form.PerformLayout();grid.CreateControl();Theme.RenderPreview(form,previewPath);form.Dispose();return;}
            if(embedded!=null){form.TopLevel=false;form.FormBorderStyle=FormBorderStyle.None;form.Dock=DockStyle.Fill;embedded.Controls.Add(form);form.Show();}
            else using(form)form.ShowDialog(owner);
        }
    }
    private string[] FieldTexts()
    {
        var forecast=autonomy.Replace("Автономность ≈ ","≈ ").Replace("Автономность · ожидаю свежие данные","◷ —").Replace("Автономность · ожидаю данные","◷ —").Replace("Автономность · недостаточно данных","◷ —").Replace("Автономность · ","◷ ");
        var chargeText=chargeTime.Replace("До 100% · ожидаю данные","До 100% —").Replace("До 100% · недостаточно данных","До 100% —");
        var values=roze?new[]{"ϟ "+rozeVoltage,"⚡ "+rozeWatts}:new[]{"ϟ "+voltage,"Вх "+watts,"Вых "+outputWatts,"▰ "+battery+" "+direction,"АКБ "+batteryCurrent+" "+direction,"АКБ "+batteryVoltage,forecast,chargeText,"АКБ вых ≈ "+batteryPower};
        var result=new List<string>();int mask=roze?fields.RozeMask:fields.InvMask;
        foreach(int i in SelectedFields())result.Add(FieldCaption(i,values[i]));
        if(fields.ShowAge)result.Add("⏱ "+DataAge.Format(OldestSelected()));
        return result.ToArray();
    }
    private void RefreshVisual(bool force)
    {
        if(menu.Visible)return;
        UpdateTip();
        var next=FieldTexts();var times=SelectedFields().Select(i=>FieldTime(i)).ToList();if(fields.ShowAge)times.Add(OldestSelected());
        var fresh=times.Select(at=>at!=default(DateTime)&&DateTime.UtcNow-at<TimeSpan.FromSeconds(30)).ToArray();
        bool layout=force||next.Length!=renderedTexts.Length;
        var widths=new int[next.Length];
        for(int i=0;i<next.Length;i++){
            int measured=FieldWidth(next[i]);
            widths[i]=layout?measured:StableWidth(renderedWidths[i],measured,(int)(16*DeviceScale()));
            if(!layout&&widths[i]!=renderedWidths[i])layout=true;
        }
        int x=0;
        for(int i=0;i<next.Length;i++){
            if(!layout&&(next[i]!=renderedTexts[i]||fresh[i]!=renderedFresh[i]))Invalidate(new Rectangle(x,0,widths[i],Height));
            x+=widths[i];
        }
        renderedTexts=next;renderedFresh=fresh;renderedWidths=widths;
        PlaceStrip(); // Also restores non-activating z-order after Explorer interactions.
        if(layout)Invalidate();
    }
    private static int StableWidth(int previous,int measured,int slack)
    {
        // Keep small digit fluctuations stable; release space held by long statuses.
        return measured>previous||previous-measured>slack?measured:previous;
    }
    private int FieldWidth(string text)
    {
        return TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + (int)(fields.Spacing*2 * DeviceScale());
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        paintCount++;base.OnPaint(e);
        var strings = renderedTexts;
        int x = 0;
        using (var pen = new Pen(Color.FromArgb(65,65,65)))
        for (int i=0; i<strings.Length; i++)
        {
            int width = renderedWidths[i];
            bool fresh=renderedFresh[i];
            var color=fresh?Color.FromArgb(fields.TextArgb):Theme.Muted;var accent=fresh?Color.FromArgb(fields.AccentArgb):Theme.Muted;
            if(!e.ClipRectangle.IntersectsWith(new Rectangle(x,0,width,Height))){x+=width;continue;}
            if (i > 0) e.Graphics.DrawLine(pen,x,Height/3,x,Height*2/3);
            int padding=(int)(fields.Spacing*DeviceScale());
            TextRenderer.DrawText(e.Graphics, strings[i], Font, new Rectangle(x+padding,0,width-padding*2,Height), !roze && strings[i].Contains("↑") ? accent : color, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            x += width;
        }
    }
    protected override void Dispose(bool disposing) { if (disposing) {if(styleWindow!=null)styleWindow.Dispose(); clock.Dispose(); menu.Dispose(); Font.Dispose(); } base.Dispose(disposing); }
}

internal sealed class WidgetFields
{
    public float FontSize {get;set;}
    public int OpacityPercent {get;set;}
    public int Spacing {get;set;}
    public bool Bold {get;set;}
    public bool ShowAge {get;set;}
    public int TextArgb {get;set;}
    public int AccentArgb {get;set;}
    public WidgetFields(){FontSize=9;OpacityPercent=100;Spacing=9;Bold=ShowAge=true;TextArgb=Theme.Text.ToArgb();AccentArgb=Theme.Accent.ToArgb();}
    public int Schema {get;set;}
    public int InvMask {get;set;}
    public int RozeMask {get;set;}
    public int[] InvOrder {get;set;}
    public int[] RozeOrder {get;set;}
    public string[] InvNames {get;set;}
    public string[] RozeNames {get;set;}
    public bool RozeSelected {get;set;}
    public bool CombineOutput {get;set;}
    public bool EmbeddingUnavailable {get;set;}
    private static string StorePath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data","widget-fields.json");}}
    internal static WidgetFields Load()
    {
        try
        {
            if(File.Exists(StorePath))
            {
                var value=new JavaScriptSerializer().Deserialize<WidgetFields>(File.ReadAllText(StorePath));
                if(value!=null && value.InvMask>0 && value.InvMask<=511 && value.RozeMask>0 && value.RozeMask<=3){value.FontSize=float.IsNaN(value.FontSize)?9:Math.Max(8,Math.Min(16,value.FontSize));value.OpacityPercent=Math.Max(30,Math.Min(100,value.OpacityPercent));value.Spacing=Math.Max(4,Math.Min(20,value.Spacing));bool migrated=value.Schema<3;if(value.Schema<1)value.InvMask|=64;if(value.Schema<2)value.InvMask|=128;if(value.Schema<3)value.InvMask|=256;if(migrated){value.Schema=3;value.Save();}return value;}
            }
        }
        catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
        return new WidgetFields {Schema=3,InvMask=459,RozeMask=3};
    }
    internal void Save(){Directory.CreateDirectory(Path.GetDirectoryName(StorePath));AppStorage.WriteText(StorePath,new JavaScriptSerializer().Serialize(this));}
}

