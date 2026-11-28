using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

internal static class DataAge
{
    internal static string Format(DateTime at)
    {
        if(at==default(DateTime))return "нет данных";
        var seconds=Math.Max(0,(DateTime.UtcNow-at).TotalSeconds);
        return seconds<60?((int)seconds)+" с":seconds<3600?((int)(seconds/60))+" мин":((int)(seconds/3600))+" ч";
    }
}
internal sealed class ConnectionDiagnostics
{
    private readonly object gate=new object();
    private readonly Dictionary<string,DateTime> received=new Dictionary<string,DateTime>();
    private readonly Queue<double> batteryIntervals=new Queue<double>();
    private long replies,errors;private int connections;private double totalMs,lastMs;
    private string state="Ожидание",command="—",failure="—";
    private DateTime errorAt,lastReply;private Form window;
    private DateTime jbdAt;private string jbdState="Ожидаю данные",jbdError="—";
    internal void JbdState(string value){lock(gate)jbdState=value;}
    internal void JbdReply(DateTime at){lock(gate){jbdAt=at;jbdState="Ответ получен";}}
    internal void JbdError(string value){lock(gate){jbdError=value;jbdState="Нет ответа · повтор подключения";}}
    private string Summary(bool jbd)
    {
        lock(gate){var at=jbd?jbdAt:lastReply;return (jbd?"JBD · батарея":"RWB1 · инвертор")+"\r\n"+(jbd?jbdState:state)+" · "+DataAge.Format(at)+(at!=default(DateTime)&&DateTime.UtcNow-at>TimeSpan.FromSeconds(jbd?15:30)?" · устарело":"");}
    }
    internal void State(string value){lock(gate)state=value;}
    internal void Connected(){lock(gate){connections++;state="Подключено";}}
    internal void Request(string value){lock(gate){command=value;state="Запрос "+value;}}
    internal void Reply(InverterSample sample,double ms){lock(gate){replies++;totalMs+=ms;lastMs=ms;lastReply=sample.TimeUtc;if(sample.Command=="HBAT"){DateTime prior;if(received.TryGetValue("HBAT",out prior)){double seconds=(sample.TimeUtc-prior).TotalSeconds;if(seconds>0){batteryIntervals.Enqueue(seconds);while(batteryIntervals.Count>20)batteryIntervals.Dequeue();}}}received[sample.Command]=sample.TimeUtc;state="Получен "+sample.Command;}}
    internal void Error(Exception error){lock(gate){errors++;failure=InverterConnectionErrors.Describe(error);errorAt=DateTime.UtcNow;state="Ошибка соединения / ожидание повтора";}}
    private string Snapshot()
    {
        lock(gate)
        {
            var text=new StringBuilder(Summary(false)+"\r\n"+Summary(true)+"\r\nПоследняя ошибка JBD: "+jbdError+"\r\n\r\nBluetooth · RWB1\r\n\r\n");
            text.AppendLine("Состояние: "+state);text.AppendLine("Последний запрос: "+command);
            text.AppendLine("Последний ответ получен: "+(lastReply==default(DateTime)?"—":lastReply.ToLocalTime().ToString("HH:mm:ss")+" · "+DataAge.Format(lastReply)+" назад"));
            text.AppendLine("Успешных соединений: "+connections+" · ответов: "+replies+" · ошибок: "+errors);
            text.AppendLine("Последний ответ: "+lastMs.ToString("0")+" мс · среднее: "+(replies==0?"—":(totalMs/replies).ToString("0")+" мс"));
            if(batteryIntervals.Count>0)text.AppendLine("Выход АКБ (HBAT): последний интервал "+batteryIntervals.Last().ToString("0.0")+" с · средний "+batteryIntervals.Average().ToString("0.0")+" с · "+batteryIntervals.Count+" интервалов.");
            text.AppendLine("\r\nВозраст основных показаний:");
            foreach(var cmd in new[]{"HGRID","HOP","HBAT"}){DateTime at;received.TryGetValue(cmd,out at);text.AppendLine(cmd+": "+DataAge.Format(at)+(at==default(DateTime)?"":" · "+at.ToLocalTime().ToString("HH:mm:ss")));}
            text.AppendLine("\r\nПоследняя ошибка: "+failure+(errorAt==default(DateTime)?"":" · "+errorAt.ToLocalTime().ToString("HH:mm:ss")));
            text.AppendLine("\r\nСтатистика за этот запуск. Задержка измеряется от отправки запроса до ответа, без паузы между командами. Ошибки включают неудачные подключения и запросы; это не счётчик всех отключений света.");
            return text.ToString();
        }
    }
    internal void Show(IWin32Window owner)
    {
        if(window!=null && !window.IsDisposed){window.Activate();return;}
        var form=new Form {Text="InvLoc · диагностика связи",ClientSize=new Size(720,540),MinimumSize=new Size(560,420),BackColor=Theme.Background,ForeColor=Theme.Text,Padding=new Padding(16)};window=form;
        var summary=new TableLayoutPanel {Dock=DockStyle.Top,Height=86,ColumnCount=2};summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        var rwb=new Label {Dock=DockStyle.Fill,ForeColor=Theme.Accent,BackColor=Theme.Surface,Padding=new Padding(10),Margin=new Padding(0,0,8,8)};
        var jbd=new Label {Dock=DockStyle.Fill,ForeColor=Theme.Accent,BackColor=Theme.Surface,Padding=new Padding(10),Margin=new Padding(0,0,0,8)};summary.Controls.Add(rwb,0,0);summary.Controls.Add(jbd,1,0);
        var box=new TextBox {Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=Theme.Background,ForeColor=Theme.Text,Font=new Font("Consolas",10),ScrollBars=ScrollBars.Vertical};
        var actions=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=44};var copy=Dashboard.ButtonFor("Копировать отчёт");var result=Dashboard.LabelFor("",9,Theme.Muted);actions.Controls.Add(copy);actions.Controls.Add(result);
        copy.Click+=delegate {try{Clipboard.SetText(Snapshot());result.Text="Скопировано";}catch(System.Runtime.InteropServices.ExternalException){result.Text="Буфер занят, повторите";}};
        Action update=delegate {rwb.Text=Summary(false);jbd.Text=Summary(true);if(!box.Focused){string text=Snapshot();if(box.Text!=text)box.Text=text;}};
        form.Controls.Add(box);form.Controls.Add(summary);form.Controls.Add(actions);update();
        var timer=new Timer {Interval=1000};timer.Tick+=delegate {update();};timer.Start();
        form.Shown+=delegate {Theme.ApplyCaption(form.Handle);};form.FormClosed+=delegate {timer.Dispose();window=null;};Dashboard.ShowToolWindow(form,owner);
    }
    internal void Close(){if(window!=null)window.Close();}
    internal static int SelfTest()
    {
        if(DataAge.Format(default(DateTime))!="нет данных" || !DataAge.Format(DateTime.UtcNow.AddSeconds(-90)).Contains("мин"))return 1;
        var test=new ConnectionDiagnostics();test.Connected();test.Request("HGRID");
        test.Reply(new InverterSample {Command="HGRID",TimeUtc=DateTime.UtcNow},120);
        test.Reply(new InverterSample {Command="HBAT",TimeUtc=DateTime.UtcNow},280);
        if(test.replies!=2 || test.connections!=1 || test.totalMs/test.replies!=200 || test.received.ContainsKey("HOP"))return 2;
        test.Error(new TimeoutException());if(test.errors!=1 || test.replies!=2)return 3;
        test.JbdReply(DateTime.UtcNow);if(!test.Summary(true).Contains("Ответ получен"))return 4;test.JbdError("Проверка");if(!test.Snapshot().Contains("Проверка"))return 5;
        return 0;
    }
}
