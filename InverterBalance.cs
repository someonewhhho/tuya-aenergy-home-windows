using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

internal sealed class InverterBalance : Form
{
    private readonly BalanceCanvas canvas=new BalanceCanvas();
    internal InverterBalance()
    {
        Text="InvLoc · баланс энергии";ClientSize=new Size(700,460);MinimumSize=new Size(520,480);
        BackColor=Theme.Background;ForeColor=Theme.Text;Controls.Add(canvas);
        Shown+=delegate {Theme.ApplyCaption(Handle);};
    }
    internal void UpdateSamples(IDictionary<string,InverterSample> samples)
    {
        canvas.Grid=Fresh(samples,"HGRID",0);canvas.Input=Fresh(samples,"HGRID",6);
        canvas.Output=Fresh(samples,"HOP",3);canvas.Soc=Fresh(samples,"HBAT",2);
        canvas.Voltage=Fresh(samples,"HBAT",1);
        var charge=Fresh(samples,"HBAT",3);var discharge=Fresh(samples,"HBAT",4);
        canvas.Net=charge.HasValue && discharge.HasValue?(double?)(charge.Value-discharge.Value):null;
        canvas.Invalidate();
    }
    internal static double? Fresh(IDictionary<string,InverterSample> samples,string command,int index)
    {
        InverterSample sample;
        if(command=="HBAT"&&JbdBleClient.Fresh(samples))samples.TryGetValue("JBMS",out sample);else samples.TryGetValue(command,out sample);
        if(sample==null || (DateTime.UtcNow-sample.TimeUtc).TotalSeconds>30 || (sample.TimeUtc-DateTime.UtcNow).TotalSeconds>5)return null;
        return InverterCards.Read(samples,command,index);
    }
    internal static string Direction(double? current)
    {
        return !current.HasValue?"Ожидаю данные":current.Value>0?"Заряжается":current.Value<0?"Разряжается":"Нет заряда и разряда";
    }
    internal static int SelfTest()
    {
        var samples=new Dictionary<string,InverterSample>{{"HBAT",new InverterSample {TimeUtc=DateTime.UtcNow,Response="(4 52.7 80 0 6"}}};
        if(Fresh(samples,"HBAT",4)!=6 || Direction(-6)!="Разряжается" || Direction(10)!="Заряжается" || Direction(0)!="Нет заряда и разряда")return 1;
        samples["HBAT"].TimeUtc=DateTime.UtcNow.AddSeconds(-31);
        if(Fresh(samples,"HBAT",4).HasValue || Fresh(samples,"HGRID",0).HasValue)return 2;
        return 0;
    }
    private sealed class BalanceCanvas : Control
    {
        internal double? Grid,Input,Output,Soc,Voltage,Net;
        internal BalanceCanvas(){Dock=DockStyle.Fill;DoubleBuffered=true;ResizeRedraw=true;BackColor=Theme.Background;}
        private static string Value(double? value,string unit){return value.HasValue?value.Value.ToString(unit=="Вт"?"0":"0.#",CultureInfo.CurrentCulture)+" "+unit:"—";}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            int boxWidth=(ClientSize.Width-112)/3;int center=ClientSize.Width/2;
            var grid=new Rectangle(20,65,boxWidth,108);var inv=new Rectangle(center-boxWidth/2,65,boxWidth,108);
            var load=new Rectangle(ClientSize.Width-20-boxWidth,65,boxWidth,108);var battery=new Rectangle(center-boxWidth/2,230,boxWidth,110);
            DrawText(g,"Баланс сейчас",new Rectangle(20,16,ClientSize.Width-40,30),15,Theme.Accent,true);
            Card(g,grid,"Город · вход",Value(Grid,"В"),Value(Input,"Вт"));
            Card(g,inv,"Инвертор","→","Питание нагрузки");
            Card(g,load,"Нагрузка","Выход",Value(Output,"Вт"));
            var batteryW=Net.HasValue && Voltage.HasValue?(double?)(Math.Abs(Net.Value)*Voltage.Value):null;
            Card(g,battery,"Батарея · "+Value(Soc,"%"),Direction(Net),Value(batteryW,"Вт")+" · "+Value(Net.HasValue?(double?)Math.Abs(Net.Value):null,"А"));
            Arrow(g,new Point(grid.Right+5,119),new Point(inv.Left-5,119),Grid.HasValue && Input.HasValue && Grid.Value>=50 && Input.Value>0);
            Arrow(g,new Point(inv.Right+5,119),new Point(load.Left-5,119),Output.HasValue && Output.Value>0);
            bool flowing=Net.HasValue && Net.Value!=0;
            Arrow(g,Net.HasValue && Net.Value<0?new Point(center,225):new Point(center,178),Net.HasValue && Net.Value<0?new Point(center,178):new Point(center,225),flowing);
            DrawText(g,"Мощность батареи ≈ напряжение × ток. Замеры получены в разное время и округлены.\nВход города включает заряд батареи. Схема показывает потоки без расчёта потерь и солнечной генерации.\nЗначения старше 30 секунд скрываются. Обновление без дополнительных запросов к инвертору.",new Rectangle(20,350,ClientSize.Width-40,ClientSize.Height-355),9,Theme.Muted,false);
        }
        private void Card(Graphics g,Rectangle r,string title,string main,string sub)
        {
            Theme.Fill(g,r,14,Theme.Surface);
            DrawText(g,title,new Rectangle(r.X+6,r.Y+10,r.Width-12,23),9,Theme.Muted,false);
            DrawText(g,main,new Rectangle(r.X+6,r.Y+36,r.Width-12,30),12,Theme.Text,true);
            DrawText(g,sub,new Rectangle(r.X+6,r.Y+74,r.Width-12,26),10,Theme.Accent,true);
        }
        private static void DrawText(Graphics g,string text,Rectangle r,int size,Color color,bool bold)
        {
            if(r.Height<=0)return;
            using(var font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular))
            using(var brush=new SolidBrush(color))
            using(var format=new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter})g.DrawString(text,font,brush,r,format);
        }
        private static void Arrow(Graphics g,Point from,Point to,bool active)
        {
            using(var pen=new Pen(active?Theme.Accent:Theme.Raised,3))
            using(var cap=new AdjustableArrowCap(4,4)){pen.CustomEndCap=cap;g.DrawLine(pen,from,to);}
        }
    }
}

