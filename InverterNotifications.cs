using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed class InverterAlertPolicy
{
    private bool? grid;
    private bool? candidate;
    private int gridCount, lowCount, highCount;
    private bool low, high, disconnected;
    private DateTime lastReply;
    private int voltageLowCount,voltageHighCount;
    private bool voltageLow,voltageHigh;
    internal event Action<string,string> Alert;
    private void Emit(string title, string body) { if (Alert != null) Alert(title,body); }
    internal void Observe(InverterSample sample, double lowLimit, DateTime now, double? highLimit = null,double? lowVoltage=null,double? highVoltage=null)
    {
        if (sample.Command != "HGRID" && sample.Command != "HBAT" && sample.Command != "HOP") return;
        if (now-sample.TimeUtc>TimeSpan.FromSeconds(30) || sample.TimeUtc>now.AddSeconds(5)) return;
        lastReply=sample.TimeUtc;
        if (disconnected) { disconnected=false; Emit("Связь восстановлена", "InvLoc снова получает показания инвертора."); }
        var values=new Dictionary<string,InverterSample> { { sample.Command,sample } };
        if (sample.Command=="HGRID")
        {
            var voltage=InverterCards.Read(values,"HGRID",0);
            if (!voltage.HasValue || double.IsNaN(voltage.Value) || double.IsInfinity(voltage.Value) || voltage.Value<0){voltageLowCount=voltageHighCount=0;return;}
            CheckVoltage(voltage.Value,lowVoltage,highVoltage);
            bool present;
            if (voltage.Value>=100) present=true;
            else if (voltage.Value<50) present=false;
            else { candidate=null; gridCount=0; return; }
            if (candidate==present) gridCount++; else { candidate=present; gridCount=1; }
            if (gridCount<2) return;
            if (!grid.HasValue) { grid=present; return; } // Startup is a baseline, not a grid transition.
            if (grid.Value==present) return;
            grid=present;
            Emit(present ? "Город восстановился" : "Город пропал", present ? "На входе инвертора " + voltage.Value.ToString("0.#") + " В." : "Напряжение города на входе инвертора отсутствует.");
        }
        if (sample.Command=="HBAT")
        {
            var soc=InverterCards.Read(values,"HBAT",2);
            if (!soc.HasValue || double.IsNaN(soc.Value) || soc.Value<0 || soc.Value>100) return;
            if (soc.Value>lowLimit+5) { low=false; lowCount=0; }
            else if (soc.Value<=lowLimit) { lowCount++; if (lowCount>=2 && !low) { low=true; Emit("Низкий заряд батареи", "Осталось " + soc.Value.ToString("0.#") + "%. Порог уведомления: " + lowLimit.ToString("0.#") + "%. Проверьте нагрузку и прогноз автономности."); } }
            else lowCount=0;
            if (highLimit.HasValue)
            {
                if (soc.Value<highLimit.Value-5) { high=false; highCount=0; }
                else if (soc.Value>=highLimit.Value) { highCount++; if (highCount>=2 && !high) { high=true; Emit("Батарея заряжена", "Заряд " + soc.Value.ToString("0.#") + "%. Достигнут заданный порог " + highLimit.Value.ToString("0.#") + "%."); } }
                else highCount=0;
            }
        }
    }
    private void CheckVoltage(double value,double? lower,double? upper)
    {
        // Absence of mains has its own alert and must not trigger undervoltage.
        if(value<50){voltageLowCount=voltageHighCount=0;return;}
        if(lower.HasValue)
        {
            if(value>=lower.Value+5){voltageLow=false;voltageLowCount=0;}
            else if(value<lower.Value){if(++voltageLowCount>=2 && !voltageLow){voltageLow=true;Emit("Низкое напряжение города",value.ToString("0.#")+" В на входе инвертора. Ниже порога "+lower.Value.ToString("0.#")+" В.");}}
            else voltageLowCount=0;
        }
        if(upper.HasValue)
        {
            if(value<=upper.Value-5){voltageHigh=false;voltageHighCount=0;}
            else if(value>upper.Value){if(++voltageHighCount>=2 && !voltageHigh){voltageHigh=true;Emit("Высокое напряжение города",value.ToString("0.#")+" В на входе инвертора. Выше порога "+upper.Value.ToString("0.#")+" В.");}}
            else voltageHighCount=0;
        }
    }
    internal void Tick(DateTime now)
    {
        if (lastReply!=default(DateTime) && !disconnected && now-lastReply>=TimeSpan.FromSeconds(30))
        { disconnected=true; candidate=null; gridCount=0; lowCount=0;voltageLowCount=voltageHighCount=0; Emit("Нет связи с инвертором", "Свежих показаний нет более 30 секунд. Последние значения могут быть устаревшими."); }
    }
    internal static int SelfTest()
    {
        var policy=new InverterAlertPolicy(); var alerts=new List<string>(); policy.Alert+=(title,body)=>alerts.Add(title);
        var now=DateTime.UtcNow;
        Action<string,string> read=(cmd,response)=>policy.Observe(new InverterSample { Command=cmd,Response=response,TimeUtc=now },25,now);
        read("HGRID","(230"); read("HGRID","(230"); if(alerts.Count!=0)return 1;
        read("HGRID","(0"); read("HGRID","(230"); if(alerts.Count!=0)return 2;
        read("HGRID","(0"); read("HGRID","(0"); read("HGRID","(0"); if(alerts.Count!=1)return 3;
        read("HGRID","(230"); read("HGRID","(230"); if(alerts.Count!=2)return 4;
        read("HBAT","(4 52 25 0 5"); read("HBAT","(4 52 25 0 5"); read("HBAT","(4 52 24 0 5"); if(alerts.Count!=3)return 5;
        read("HBAT","(4 52 31 0 0"); read("HBAT","(4 52 25 0 5"); read("HBAT","(4 52 25 0 5"); if(alerts.Count!=4)return 6;
        policy.Tick(now.AddSeconds(31)); policy.Tick(now.AddSeconds(50)); if(alerts.Count!=5)return 7;
        now=now.AddSeconds(51); read("HOP","(230 50 400 350"); if(alerts.Count!=6)return 8;
        var custom=new InverterAlertPolicy(); int count=0; custom.Alert+=(title,body)=>count++;
        for(int i=0;i<2;i++)custom.Observe(new InverterSample {Command="HBAT",Response="(4 52 50 0 5",TimeUtc=now},50,now,90);
        if(count!=1)return 9;
        for(int i=0;i<2;i++)custom.Observe(new InverterSample {Command="HBAT",Response="(4 52 90 5 0",TimeUtc=now},50,now,90);
        if(count!=2)return 10;
        if(NotificationSettings.Clamp(new Point(-1600,100),new Size(360,132),new Rectangle(-1920,0,1920,1080))!=new Point(-1600,100))return 11;
        if(NotificationSettings.Clamp(new Point(-9999,5000),new Size(360,132),new Rectangle(-1920,0,1920,1080))!=new Point(-1920,948))return 12;
        var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
        var location=new NotificationSettings {CustomPosition=true,MonitorDevice="test-monitor-3",OffsetX=123,OffsetY=456};
        var restored=serializer.Deserialize<NotificationSettings>(serializer.Serialize(location));
        if(!restored.CustomPosition || restored.MonitorDevice!="test-monitor-3" || restored.OffsetX!=123 || restored.OffsetY!=456)return 13;
        var volts=new InverterAlertPolicy();var voltageAlerts=new List<string>();volts.Alert+=(title,body)=>{if(title.Contains("напряжение города"))voltageAlerts.Add(title);};
        Action<double> voltageRead=v=>volts.Observe(new InverterSample {Command="HGRID",Response="("+v.ToString(System.Globalization.CultureInfo.InvariantCulture),TimeUtc=now},25,now,null,180,250);
        voltageRead(179);voltageRead(200);voltageRead(179);if(voltageAlerts.Count!=0)return 14;
        voltageRead(179);voltageRead(178);if(voltageAlerts.Count!=1)return 15;
        voltageRead(181);voltageRead(179);voltageRead(179);if(voltageAlerts.Count!=1)return 16;
        voltageRead(185);voltageRead(179);voltageRead(179);if(voltageAlerts.Count!=2)return 17;
        voltageRead(251);voltageRead(251);voltageRead(252);if(voltageAlerts.Count!=3)return 18;
        voltageRead(245);voltageRead(251);voltageRead(251);if(voltageAlerts.Count!=4)return 19;
        voltageRead(200);voltageRead(0);voltageRead(0);if(voltageAlerts.Count!=4)return 20;
        var old=serializer.Deserialize<NotificationSettings>("{\"Enabled\":true}");if(old.DisplaySeconds!=20 || old.LowVoltageEnabled || old.HighVoltageEnabled)return 21;
        var duration=serializer.Deserialize<NotificationSettings>(serializer.Serialize(new NotificationSettings {DisplaySeconds=7,LowVoltageEnabled=true,LowVoltage=190}));if(duration.DisplaySeconds!=7 || !duration.LowVoltageEnabled || duration.LowVoltage!=190)return 22;
        return 0;
    }
}
internal sealed class InverterToast : Form
{
    private readonly Label heading, body;
    private readonly ToastGlow glow=new ToastGlow();
    private readonly Timer expiry=new Timer { Interval=250 };
    private DateTime expires;
    internal Func<Size,Point> PositionForSize;
    internal Func<int> DurationSeconds;
    internal Func<string,Color> ColorForEvent;
    private Color neon=Theme.Accent;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var p=base.CreateParams; p.ExStyle|=0x08000000; if(!ShowInTaskbar)p.ExStyle|=0x80; return p; } }
    internal InverterToast()
    {
        Text="Tuya Desk · уведомление"; AccessibleName=Text;
        FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=Array.IndexOf(Environment.GetCommandLineArgs(),"--notification-preview")>=0; TopMost=true; Opacity=0.96;
        BackColor=Theme.Surface; ForeColor=Theme.Text; StartPosition=FormStartPosition.Manual;DoubleBuffered=true;
        ClientSize=new Size(368,124); Font=new Font("Segoe UI",10);
        Theme.Round(this,10);
        var content=new Panel {BackColor=Theme.Surface,Bounds=new Rectangle(0,0,368,124)};Theme.Round(content,10);Controls.Add(content);
        heading=Dashboard.LabelFor("",11,Theme.Accent); heading.AutoSize=false; heading.SetBounds(14,10,306,26); content.Controls.Add(heading);
        body=Dashboard.LabelFor("",10,Theme.Text); body.AutoSize=false; body.SetBounds(14,41,330,70); content.Controls.Add(body);
        var close=Dashboard.LabelFor("×",15,Theme.Muted); close.Location=new Point(338,4); close.Cursor=Cursors.Hand; close.AccessibleName="Закрыть уведомление"; close.Click+=delegate { Dismiss(); }; content.Controls.Add(close);
        expiry.Tick+=delegate { if (DateTime.UtcNow>=expires) Dismiss(); };
        LocationChanged+=delegate {if(Visible)glow.MoveTo(Bounds);};
        VisibleChanged+=delegate {if(!Visible)glow.Hide();};
    }
    internal void Present(string title,string message,int? seconds=null,Color? previewColor=null)
    {
        neon=previewColor??(ColorForEvent==null?Theme.Accent:ColorForEvent(title));heading.ForeColor=neon;Invalidate();
        heading.Text=title; body.Text=message;
        var area=Screen.PrimaryScreen.WorkingArea;
        Location=PositionForSize==null ? new Point(area.Right-Width-12,area.Bottom-Height-12) : PositionForSize(Size);
        expires=DateTime.UtcNow.AddSeconds(seconds??(DurationSeconds==null?20:DurationSeconds())); expiry.Start();glow.Present(Bounds,neon); if(!Visible)Show();glow.Owner=this;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using(var path=Theme.Rounded(new Rectangle(0,0,Width-1,Height-1),10))
        using(var pen=new Pen(Color.FromArgb(215,neon),1))e.Graphics.DrawPath(pen,path);
    }
    internal static int RenderPreview(string path)
    {
        using(var toast=new InverterToast()){
            toast.heading.Text="Проверка уведомления";toast.body.Text="Это пример уведомления InvLoc. Окно исчезнет через 20 с.";
            using(var bitmap=new Bitmap(toast.Width,toast.Height)){toast.DrawToBitmap(bitmap,new Rectangle(Point.Empty,toast.Size));
                using(var g=Graphics.FromImage(bitmap))foreach(Control container in toast.Controls)foreach(Control label in container.Controls){var bounds=label.Bounds;bounds.Offset(container.Location);TextRenderer.DrawText(g,label.Text,label.Font,bounds,label.ForeColor,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);}
                bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
        }return 0;
    }
    private void Dismiss() { expiry.Stop(); Hide(); }
    protected override void Dispose(bool disposing) { if(disposing){expiry.Dispose();glow.Dispose();} base.Dispose(disposing); }
}
internal sealed class NotificationSettings
{
    public bool Enabled {get;set;}
    public bool GridLost {get;set;}
    public bool GridBack {get;set;}
    public bool LinkLost {get;set;}
    public bool LinkBack {get;set;}
    public bool LowEnabled {get;set;}
    public double LowPercent {get;set;}
    public bool HighEnabled {get;set;}
    public double HighPercent {get;set;}
    public bool CustomPosition {get;set;}
    public string MonitorDevice {get;set;}
    public int OffsetX {get;set;}
    public int OffsetY {get;set;}
    public int DisplaySeconds {get;set;}
    public bool LowVoltageEnabled {get;set;}
    public bool HighVoltageEnabled {get;set;}
    public double LowVoltage {get;set;}
    public double HighVoltage {get;set;}
    public Dictionary<string,int> EventColors {get;set;}
    internal static readonly string[] EventNames={"Город пропал","Город восстановился","Нет связи с инвертором","Связь восстановлена","Низкий заряд батареи","Батарея заряжена","Низкое напряжение города","Высокое напряжение города"};
    internal static Dictionary<string,int> DefaultColors()
    {
        var colors=new[]{Color.FromArgb(255,85,110),Color.FromArgb(90,255,170),Color.FromArgb(255,165,70),Color.FromArgb(90,210,255),Color.FromArgb(255,95,130),Color.FromArgb(110,255,160),Color.FromArgb(255,190,60),Color.FromArgb(215,105,255)};
        var result=new Dictionary<string,int>();for(int i=0;i<EventNames.Length;i++)result[EventNames[i]]=colors[i].ToArgb();return result;
    }
    internal Color EventColor(string name){int argb;return EventColors!=null && EventColors.TryGetValue(name,out argb)?Color.FromArgb(255,Color.FromArgb(argb)):Theme.Accent;}
    internal Point Position(Size size)
    {
        var screen=Screen.PrimaryScreen;bool useCustom=false;
        if(CustomPosition)foreach(var candidate in Screen.AllScreens)if(candidate.DeviceName==MonitorDevice){screen=candidate;useCustom=true;break;}
        var area=screen.WorkingArea;
        var point=useCustom ? new Point(area.Left+OffsetX,area.Top+OffsetY) : new Point(area.Right-size.Width-12,area.Bottom-size.Height-12);
        return Clamp(point,size,area);
    }
    internal static Point Clamp(Point point,Size size,Rectangle area)
    {
        return new Point(Math.Max(area.Left,Math.Min(point.X,area.Right-size.Width)),Math.Max(area.Top,Math.Min(point.Y,area.Bottom-size.Height)));
    }
    public NotificationSettings() { Enabled=GridLost=GridBack=LinkLost=LinkBack=LowEnabled=true; LowPercent=25; HighPercent=90;DisplaySeconds=20;LowVoltage=180;HighVoltage=250;EventColors=DefaultColors(); }
}
internal sealed class InverterNotifications : IDisposable
{
    private InverterAlertPolicy policy=new InverterAlertPolicy();
    private readonly InverterToast popup=new InverterToast();
    private readonly Timer timer=new Timer { Interval=1000 };
    private readonly Queue<string[]> pending=new Queue<string[]>();
    private bool monitoring;
    private Form settingsWindow;
    private Form placementWindow;
    private Form colorsWindow;
    private NotificationSettings settings=new NotificationSettings();
    private readonly string settingsPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data","notifications.json");
    internal bool Enabled { get { return settings.Enabled && AppFeatures.Current.Notifications; } }
    internal void ApplyFeatures(){timer.Enabled=AppFeatures.Current.Notifications;if(!AppFeatures.Current.Notifications){popup.Hide();pending.Clear();if(settingsWindow!=null)settingsWindow.Close();if(placementWindow!=null)placementWindow.Close();}}
    internal InverterNotifications()
    {
        try
        {
            if(File.Exists(settingsPath))
            {
                var loaded=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<NotificationSettings>(File.ReadAllText(settingsPath));
                if(loaded!=null && loaded.LowPercent>=1 && loaded.LowPercent<=99 && loaded.HighPercent>=1 && loaded.HighPercent<=100)settings=loaded;
            }
            else
            {
                var legacy=Path.ChangeExtension(settingsPath,"txt");bool enabled;
                if(File.Exists(legacy) && bool.TryParse(File.ReadAllText(legacy),out enabled))settings.Enabled=enabled;
            }
        } catch(IOException) { } catch(UnauthorizedAccessException) { } catch(ArgumentException) { }
        ConnectPolicy();
        settings.DisplaySeconds=Math.Max(3,Math.Min(120,settings.DisplaySeconds));
        if(settings.LowVoltage<50 || settings.LowVoltage>300)settings.LowVoltage=180;
        if(settings.HighVoltage<50 || settings.HighVoltage>300)settings.HighVoltage=250;
        popup.PositionForSize=delegate(Size size){return settings.Position(size);};
        popup.DurationSeconds=delegate{return settings.DisplaySeconds;};
        popup.ColorForEvent=delegate(string title){return settings.EventColor(title);};
        timer.Tick+=delegate { if(monitoring)policy.Tick(DateTime.UtcNow); if(Enabled && placementWindow==null && !popup.Visible && pending.Count>0) { var next=pending.Dequeue(); popup.Present(next[0],next[1]); } };
        timer.Start();
    }
    private void ConnectPolicy()
    {
        policy.Alert+=delegate(string title,string message) {
            if(!Enabled || title=="Город пропал" && !settings.GridLost || title=="Город восстановился" && !settings.GridBack || title=="Нет связи с инвертором" && !settings.LinkLost || title=="Связь восстановлена" && !settings.LinkBack || title=="Низкий заряд батареи" && !settings.LowEnabled || title=="Батарея заряжена" && !settings.HighEnabled)return;
            message=DateTime.Now.ToString("HH:mm:ss") + " · " + message;
            if(!popup.Visible && placementWindow==null)popup.Present(title,message); else if(pending.Count<5)pending.Enqueue(new[]{title,message});
        };
    }
    internal void SetMonitoring(bool value)
    {
        monitoring=value;
        if(!value) { policy=new InverterAlertPolicy(); ConnectPolicy(); pending.Clear(); }
    }
    internal void Observe(InverterSample sample,double reserve) { if(monitoring && AppFeatures.Current.Notifications)policy.Observe(sample,settings.LowPercent,DateTime.UtcNow,settings.HighEnabled ? (double?)settings.HighPercent : null,settings.LowVoltageEnabled?(double?)settings.LowVoltage:null,settings.HighVoltageEnabled?(double?)settings.HighVoltage:null); }
    internal void Preview(int? seconds=null) {int duration=seconds??settings.DisplaySeconds;popup.Present("Проверка уведомления", "Это пример уведомления InvLoc. Окно исчезнет через "+duration+" с.",duration); }
    internal void ShowSettings(IWin32Window owner)
    {
        if(settingsWindow!=null && !settingsWindow.IsDisposed) { settingsWindow.Activate(); return; }
        var form=new Form { Text="Настройка уведомлений",ClientSize=new Size(610,680),StartPosition=FormStartPosition.CenterParent,BackColor=Theme.Background,ForeColor=Theme.Text,Font=new Font("Segoe UI",10),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false };
        settingsWindow=form;
        var root=new TableLayoutPanel { Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(16),ColumnCount=2,RowCount=13 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,78));root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,22));
        Func<string,bool,CheckBox> check=(text,value)=>new ThemeCheckBox {Text=text,Checked=value,AutoSize=true,Margin=new Padding(0,1,0,2)};
        var enabled=check("Уведомления включены",settings.Enabled);root.Controls.Add(enabled,0,0);root.SetColumnSpan(enabled,2);
        var low=check("Заряд батареи достиг порога и ниже, %",settings.LowEnabled);
        var lowNumber=new NumericUpDown {Minimum=1,Maximum=99,Value=(decimal)settings.LowPercent,Dock=DockStyle.Top};root.Controls.Add(low,0,1);root.Controls.Add(lowNumber,1,1);
        var high=check("Заряд батареи достиг порога и выше, %",settings.HighEnabled);
        var highNumber=new NumericUpDown {Minimum=1,Maximum=100,Value=(decimal)settings.HighPercent,Dock=DockStyle.Top};root.Controls.Add(high,0,2);root.Controls.Add(highNumber,1,2);
        var gridLost=check("Город пропал",settings.GridLost);var gridBack=check("Город восстановился",settings.GridBack);
        var linkLost=check("Потеря связи с инвертором",settings.LinkLost);var linkBack=check("Связь восстановлена",settings.LinkBack);
        var checks=new[]{gridLost,gridBack,linkLost,linkBack};for(int i=0;i<checks.Length;i++){root.Controls.Add(checks[i],0,i+3);root.SetColumnSpan(checks[i],2);}
        var lowV=check("Напряжение города ниже, В",settings.LowVoltageEnabled);var highV=check("Напряжение города выше, В",settings.HighVoltageEnabled);
        var lowVNumber=new NumericUpDown {Minimum=50,Maximum=300,Value=(decimal)settings.LowVoltage,Dock=DockStyle.Top};
        var highVNumber=new NumericUpDown {Minimum=50,Maximum=300,Value=(decimal)settings.HighVoltage,Dock=DockStyle.Top};
        root.Controls.Add(lowV,0,7);root.Controls.Add(lowVNumber,1,7);root.Controls.Add(highV,0,8);root.Controls.Add(highVNumber,1,8);
        var durationNumber=new NumericUpDown {Minimum=3,Maximum=120,Value=settings.DisplaySeconds,Dock=DockStyle.Top};
        root.Controls.Add(Dashboard.LabelFor("Время показа, секунд (3–120)",10,Theme.Text),0,9);root.Controls.Add(durationNumber,1,9);
        var note=Dashboard.LabelFor("Пороги подтверждаются двумя замерами. Повтор по заряду — после возврата на 5 п.п., по напряжению — на 5 В. При напряжении ниже 50 В используется событие «Город пропал». Потеря связи — через 30 с. Настройки не меняют параметры инвертора.",9,Theme.Muted);note.MaximumSize=new Size(570,0);root.Controls.Add(note,0,10);root.SetColumnSpan(note,2);
        var buttons=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Fill,WrapContents=false};
        var locationButtons=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Fill,WrapContents=false};
        var choose=Dashboard.ButtonFor("Выбрать область");var reset=Dashboard.ButtonFor("Вернуть к трею");
        choose.Click+=delegate{ChoosePosition(form);};
        reset.Click+=delegate{
            var previous=settings.CustomPosition;settings.CustomPosition=false;
            try{SaveSettings();Preview();}catch(Exception error){settings.CustomPosition=previous;MessageBox.Show(form,error.Message,"Не удалось сохранить область");}
        };
        locationButtons.Controls.Add(choose);locationButtons.Controls.Add(reset);root.Controls.Add(locationButtons,0,11);root.SetColumnSpan(locationButtons,2);
        var colorsButton=Dashboard.ButtonFor("Цвета событий");locationButtons.Controls.Add(colorsButton);
        var preview=Dashboard.ButtonFor("Показать пример");var save=Dashboard.ButtonFor("Сохранить");preview.Click+=delegate{Preview((int)durationNumber.Value);};
        save.Click+=delegate{
            if(low.Checked && high.Checked && lowNumber.Value>=highNumber.Value){MessageBox.Show(form,"Верхний порог должен быть выше нижнего.","Проверьте пороги");return;}
            if(lowV.Checked && highV.Checked && lowVNumber.Value>=highVNumber.Value){MessageBox.Show(form,"Верхний порог напряжения должен быть выше нижнего.","Проверьте пороги");return;}
            var next=new NotificationSettings {Enabled=enabled.Checked,LowEnabled=low.Checked,LowPercent=(double)lowNumber.Value,HighEnabled=high.Checked,HighPercent=(double)highNumber.Value,GridLost=gridLost.Checked,GridBack=gridBack.Checked,LinkLost=linkLost.Checked,LinkBack=linkBack.Checked,CustomPosition=settings.CustomPosition,MonitorDevice=settings.MonitorDevice,OffsetX=settings.OffsetX,OffsetY=settings.OffsetY};
            next.DisplaySeconds=(int)durationNumber.Value;next.LowVoltageEnabled=lowV.Checked;next.HighVoltageEnabled=highV.Checked;next.LowVoltage=(double)lowVNumber.Value;next.HighVoltage=(double)highVNumber.Value;
            next.EventColors=settings.EventColors;
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                AppStorage.WriteText(settingsPath,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(next));settings=next;
                pending.Clear();popup.Hide();policy=new InverterAlertPolicy();ConnectPolicy();form.Close();
            }catch(Exception error){MessageBox.Show(form,error.Message,"Не удалось сохранить настройку");}
        };
        buttons.Controls.Add(preview);buttons.Controls.Add(save);root.Controls.Add(buttons,0,12);root.SetColumnSpan(buttons,2);
        // Reuse the existing inputs and handlers, arranging them by purpose.
        root.SuspendLayout();
        int[] rowMap={0,2,3,5,6,10,11,7,8,13,18,16,19};
        var positions=new List<Tuple<Control,int,int,int>>();foreach(Control input in root.Controls){var cell=root.GetPositionFromControl(input);positions.Add(Tuple.Create(input,cell.Column,rowMap[cell.Row],root.GetColumnSpan(input)));}root.Controls.Clear();foreach(var item in positions){root.Controls.Add(item.Item1,item.Item2,item.Item3);root.SetColumnSpan(item.Item1,item.Item4);}
        root.RowCount=20;root.RowStyles.Clear();for(int i=0;i<20;i++)root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        foreach(var section in new[]{Tuple.Create(1,"Батарея"),Tuple.Create(4,"Город и напряжение"),Tuple.Create(9,"Связь"),Tuple.Create(12,"Оформление и время"),Tuple.Create(15,"Расположение на экране")}){
            var title=Dashboard.LabelFor(section.Item2,10,Theme.Accent);title.Margin=new Padding(0,4,0,3);root.Controls.Add(title,0,section.Item1);root.SetColumnSpan(title,2);
        }
        locationButtons.Controls.Remove(colorsButton);buttons.Controls.Remove(preview);
        var appearance=new FlowLayoutPanel {AutoSize=true,Dock=DockStyle.Fill,WrapContents=true};appearance.Controls.Add(colorsButton);appearance.Controls.Add(preview);root.Controls.Add(appearance,0,14);root.SetColumnSpan(appearance,2);
        root.Controls.Remove(buttons);buttons.Dock=DockStyle.Bottom;buttons.Height=48;buttons.AutoSize=false;buttons.Padding=new Padding(16,4,0,0);
        root.ResumeLayout(true);
        Action updateInputs=delegate {lowNumber.Enabled=enabled.Checked&&low.Checked;highNumber.Enabled=enabled.Checked&&high.Checked;lowVNumber.Enabled=enabled.Checked&&lowV.Checked;highVNumber.Enabled=enabled.Checked&&highV.Checked;};
        foreach(var box in new[]{enabled,low,high,lowV,highV})box.CheckedChanged+=delegate {updateInputs();};updateInputs();
        var pages=new Panel {Dock=DockStyle.Fill};var mainPage=new Panel {Dock=DockStyle.Fill};var colorPage=new Panel {Dock=DockStyle.Fill,Visible=false};mainPage.Controls.Add(root);mainPage.Controls.Add(buttons);pages.Controls.Add(mainPage);pages.Controls.Add(colorPage);
        var navigation=new FlowLayoutPanel {Dock=DockStyle.Top,Height=44,WrapContents=false};var eventsButton=(ThemeButton)Dashboard.ButtonFor("События и размещение",true);var colorButton=(ThemeButton)Dashboard.ButtonFor("Цвета событий");navigation.Controls.Add(eventsButton);navigation.Controls.Add(colorButton);
        Action showMain=delegate {mainPage.Show();colorPage.Hide();eventsButton.SetPrimary(true);colorButton.SetPrimary(false);};
        Action showColors=delegate {if(colorsWindow==null||colorsWindow.IsDisposed)EditColors(form,colorPage,showMain);mainPage.Hide();colorPage.Show();colorPage.BringToFront();eventsButton.SetPrimary(false);colorButton.SetPrimary(true);};
        eventsButton.Click+=delegate {showMain();};colorButton.Click+=delegate {showColors();};colorsButton.Click+=delegate {showColors();};
        form.Controls.Add(pages);form.Controls.Add(navigation);Theme.Inputs(form);form.FormClosed+=delegate{settingsWindow=null;};Dashboard.ShowToolWindow(form,owner);
    }
    private void SaveSettings()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
        AppStorage.WriteText(settingsPath,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(settings));
    }
    internal static int RenderColorsPreview(string path){using(var notifications=new InverterNotifications()){notifications.EditColors(null,null,null,path);}return 0;}
    private void EditColors(IWin32Window owner,Control embedded=null,Action saved=null,string previewPath=null)
    {
        if(colorsWindow!=null && !colorsWindow.IsDisposed){colorsWindow.Activate();return;}
        var form=new Form {Text="Цвета уведомлений",ClientSize=new Size(620,430),BackColor=Theme.Background,ForeColor=Theme.Text,Font=new Font("Segoe UI",10),Padding=new Padding(16),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false};colorsWindow=form;
        var draft=NotificationSettings.DefaultColors();if(settings.EventColors!=null)foreach(var pair in settings.EventColors)draft[pair.Key]=pair.Value;
        var root=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=10};root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,24));root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,24));
        for(int i=0;i<NotificationSettings.EventNames.Length;i++)
        {
            var name=NotificationSettings.EventNames[i];var color=Color.FromArgb(draft[name]);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,40));root.Controls.Add(Dashboard.LabelFor(name,10,Theme.Text),0,i);
            var choose=Dashboard.ButtonFor("Выбрать");
            var swatch=new Panel {BackColor=color,Size=new Size(14,14),Margin=new Padding(4,11,8,0)};Theme.Round(swatch,7);
            var colorChoice=new FlowLayoutPanel {AutoSize=true,WrapContents=false,Dock=DockStyle.Fill};colorChoice.Controls.Add(swatch);colorChoice.Controls.Add(choose);
            choose.Click+=delegate {using(var dialog=new ColorDialog {Color=Color.FromArgb(draft[name]),FullOpen=true})if(dialog.ShowDialog(form)==DialogResult.OK){draft[name]=dialog.Color.ToArgb();swatch.BackColor=dialog.Color;}};root.Controls.Add(colorChoice,1,i);
            var preview=Dashboard.ButtonFor("Пример");preview.Click+=delegate {popup.Present(name,"Предпросмотр цвета этого события.",settings.DisplaySeconds,Color.FromArgb(draft[name]));};root.Controls.Add(preview,2,i);
        }
        var note=Dashboard.LabelFor("Цвет применяется к неоновому контуру и заголовку. «Пример» не меняет состояние устройств.",9,Theme.Muted);note.MaximumSize=new Size(570,0);root.Controls.Add(note,0,8);root.SetColumnSpan(note,3);
        var save=Dashboard.ButtonFor("Сохранить цвета");root.Controls.Add(save,0,9);save.Click+=delegate {var previous=settings.EventColors;settings.EventColors=draft;try{SaveSettings();form.Close();}catch(Exception error){settings.EventColors=previous;MessageBox.Show(form,error.Message,"Не удалось сохранить цвета");}};
        form.Controls.Add(root);form.Shown+=delegate {Theme.ApplyCaption(form.Handle);};form.FormClosed+=delegate {colorsWindow=null;if(saved!=null)saved();};if(previewPath!=null){form.CreateControl();form.PerformLayout();Theme.RenderPreview(root,previewPath);form.Dispose();return;}if(embedded!=null){form.TopLevel=false;form.FormBorderStyle=FormBorderStyle.None;form.Dock=DockStyle.Fill;embedded.Controls.Add(form);form.Show();}else Dashboard.ShowToolWindow(form,owner);
    }
    private void ChoosePosition(IWin32Window owner)
    {
        if(placementWindow!=null && !placementWindow.IsDisposed){placementWindow.Activate();return;}
        popup.Hide();
        var form=new Form {Text="Область уведомления · перетащите окно",ClientSize=popup.ClientSize,FormBorderStyle=FormBorderStyle.None,BackColor=Theme.Raised,ForeColor=Theme.Text,TopMost=true,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=settings.Position(popup.Size),Font=new Font("Segoe UI",9),KeyPreview=true};
        placementWindow=form;
        var title=Dashboard.LabelFor("Место уведомлений · перетащите",11,Theme.Accent);title.SetBounds(12,10,335,24);title.AutoSize=false;
        var body=Dashboard.LabelFor("Переместите на любой монитор. Здесь будут появляться уведомления.",9,Theme.Text);body.AutoSize=false;body.SetBounds(12,38,335,38);
        var save=Dashboard.ButtonFor("Закрепить здесь");save.SetBounds(12,87,177,33);save.AutoSize=false;
        var cancel=Dashboard.ButtonFor("Отмена");cancel.SetBounds(198,87,105,33);cancel.AutoSize=false;
        form.Controls.AddRange(new Control[]{title,body,save,cancel});
        bool dragging=false;Point start=Point.Empty,origin=Point.Empty;
        Action<Control> dragTarget=control=>{
            control.Cursor=Cursors.SizeAll;
            control.MouseDown+=delegate(object sender,MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;dragging=true;start=Cursor.Position;origin=form.Location;control.Capture=true;};
            control.MouseMove+=delegate{if(dragging){var cursor=Cursor.Position;form.Location=new Point(origin.X+cursor.X-start.X,origin.Y+cursor.Y-start.Y);}};
            control.MouseUp+=delegate{dragging=false;control.Capture=false;};
        };
        dragTarget(form);dragTarget(title);dragTarget(body);
        save.Click+=delegate{
            var screen=Screen.FromRectangle(form.Bounds);var point=NotificationSettings.Clamp(form.Location,popup.Size,screen.WorkingArea);
            var previous=settings.CustomPosition;var previousMonitor=settings.MonitorDevice;int previousX=settings.OffsetX,previousY=settings.OffsetY;
            settings.CustomPosition=true;settings.MonitorDevice=screen.DeviceName;settings.OffsetX=point.X-screen.WorkingArea.Left;settings.OffsetY=point.Y-screen.WorkingArea.Top;
            try{SaveSettings();form.Close();Preview();}
            catch(Exception error){settings.CustomPosition=previous;settings.MonitorDevice=previousMonitor;settings.OffsetX=previousX;settings.OffsetY=previousY;MessageBox.Show(form,error.Message,"Не удалось сохранить область");}
        };
        cancel.Click+=delegate{form.Close();};form.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape)form.Close();};
        form.FormClosed+=delegate{placementWindow=null;};form.Show(owner);
    }
    public void Dispose() { timer.Dispose();if(colorsWindow!=null)colorsWindow.Dispose(); if(placementWindow!=null)placementWindow.Dispose(); if(settingsWindow!=null)settingsWindow.Dispose(); popup.Dispose(); }
}

// Per-pixel alpha halo: transparent outside the colored light, no dark backing.
internal sealed class ToastGlow : Form
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]private struct Pt {public int X,Y;public Pt(int x,int y){X=x;Y=y;}}
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]private struct Sz {public int X,Y;public Sz(int x,int y){X=x;Y=y;}}
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,Pack=1)]private struct Blend {public byte Op,Flags,Alpha,Format;}
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dst,ref Pt p,ref Sz s,IntPtr src,ref Pt origin,int key,ref Blend blend,int flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern IntPtr GetDC(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")]private static extern int ReleaseDC(IntPtr h,IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]private static extern bool DeleteObject(IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")]private static extern bool DeleteDC(IntPtr dc);
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x80000|0x20|0x80|0x08000000;return p;}}
    internal ToastGlow(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;}
    internal void MoveTo(Rectangle bounds){Location=new Point(bounds.X-14,bounds.Y-14);}
    internal void Present(Rectangle bounds,Color color)
    {
        Bounds=new Rectangle(bounds.X-14,bounds.Y-14,bounds.Width+28,bounds.Height+28);
        using(var bitmap=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
            using(var g=Graphics.FromImage(bitmap)){
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                for(int spread=13;spread>=1;spread--){int alpha=(int)(150*Math.Exp(-spread*spread/95.0));
                    using(var path=Theme.Rounded(new Rectangle(14-spread,14-spread,bounds.Width+2*spread-1,bounds.Height+2*spread-1),10+spread))
                    using(var pen=new Pen(Color.FromArgb(alpha,color),2))g.DrawPath(pen,path);
                }
            }
            IntPtr screen=GetDC(IntPtr.Zero),memory=CreateCompatibleDC(screen),image=bitmap.GetHbitmap(Color.FromArgb(0)),old=SelectObject(memory,image);
            try{var point=new Pt(Left,Top);var size=new Sz(Width,Height);var origin=new Pt(0,0);var blend=new Blend {Op=0,Alpha=255,Format=1};UpdateLayeredWindow(Handle,screen,ref point,ref size,memory,ref origin,0,ref blend,2);}
            finally{SelectObject(memory,old);DeleteObject(image);DeleteDC(memory);ReleaseDC(IntPtr.Zero,screen);}
        }
        if(!Visible)Show();
    }
}
