using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class AutonomySettings
{
    private Form editWindow;
    public double CapacityAh { get; set; }
    public double NominalVoltage { get; set; }
    public double ReservePct { get; set; }
    public double EfficiencyPct { get; set; }
    public double IdleWatts { get; set; }
    public bool Confirmed { get; set; }
    internal static string StorePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "autonomy.json"); } }
    internal static AutonomySettings Load()
    {
        try { if (File.Exists(StorePath)) { var value = new JavaScriptSerializer().Deserialize<AutonomySettings>(File.ReadAllText(StorePath)); if (value != null && value.CapacityAh > 0 && value.NominalVoltage > 0 && value.ReservePct >= 0 && value.ReservePct < 100 && value.EfficiencyPct > 0 && value.EfficiencyPct <= 100 && value.IdleWatts >= 0) return value; } } catch (IOException) { } catch (ArgumentException) { }
        return new AutonomySettings { CapacityAh = 100, NominalVoltage = 51.2, ReservePct = 20, EfficiencyPct = 90, IdleWatts = 30, Confirmed = false };
    }
    internal void Edit(IWin32Window owner, Action saved,string previewPath=null)
    {
        if (editWindow != null && !editWindow.IsDisposed) { if(owner is SettingsWindow)Dashboard.ShowToolWindow(editWindow,owner);else editWindow.Activate(); return; }
        var dialog = new Form { Text = "Прогноз автономности · параметры", StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(570, 420), BackColor = Theme.Background, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        editWindow = dialog;
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 8 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
            var values = new[] { CapacityAh, NominalVoltage, ReservePct, EfficiencyPct, IdleWatts };
            var labels = new[] { "Ёмкость батареи, А·ч", "Номинальное напряжение батареи, В", "Остаток заряда, до которого считаем, %", "КПД инвертора под нагрузкой, %", "Собственное потребление инвертора, Вт" };
            var boxes = new NumericUpDown[5];
            for (int i=0;i<5;i++)
            {
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
                boxes[i] = new NumericUpDown { DecimalPlaces = 1, Minimum = i == 2 || i == 4 ? 0 : 1, Maximum = i == 2 ? 99 : i == 3 ? 100 : 10000, Value = (decimal)values[i], Dock = DockStyle.Top };
                root.Controls.Add(Dashboard.LabelFor(labels[i], 10, Theme.Text), 0, i); root.Controls.Add(boxes[i],1,i);
            }
            var confirmed = new ThemeCheckBox { Text = "Ёмкость и напряжение сверены с паспортом батареи", Checked = Confirmed, AutoSize = true };
            root.Controls.Add(confirmed,0,5); root.SetColumnSpan(confirmed,2);
            var note = Dashboard.LabelFor("Паспортные значения используются для резервного расчёта. При прямом разряде JBD прогноз использует остаток ёмкости и ток батареи; КПД и собственное потребление повторно не вычитаются. При расчёте по выходу инвертора используются заданные выше КПД и собственное потребление. Неподтверждённый паспорт отмечается *.",9,Theme.Muted);
            note.MaximumSize = new Size(530,0); root.Controls.Add(note,0,6); root.SetColumnSpan(note,2);
            var save = Dashboard.ButtonFor("Сохранить"); root.Controls.Add(save,1,7);
            save.Click += delegate {
                try
                {
                    var next = new AutonomySettings { CapacityAh=(double)boxes[0].Value, NominalVoltage=(double)boxes[1].Value, ReservePct=(double)boxes[2].Value, EfficiencyPct=(double)boxes[3].Value, IdleWatts=(double)boxes[4].Value, Confirmed=confirmed.Checked };
                    Directory.CreateDirectory(Path.GetDirectoryName(StorePath)); AppStorage.WriteText(StorePath,new JavaScriptSerializer().Serialize(next));
                    CapacityAh=next.CapacityAh; NominalVoltage=next.NominalVoltage; ReservePct=next.ReservePct; EfficiencyPct=next.EfficiencyPct; IdleWatts=next.IdleWatts; Confirmed=next.Confirmed;
                    saved(); dialog.Close();
                } catch(Exception error) { MessageBox.Show(dialog,error.Message,"Не удалось сохранить параметры"); }
            };
            dialog.Controls.Add(root); Theme.Inputs(dialog);
            dialog.FormClosed += delegate { editWindow = null; };
            if(previewPath!=null){dialog.FormBorderStyle=FormBorderStyle.None;dialog.CreateControl();dialog.PerformLayout();Theme.RenderPreview(root,previewPath);dialog.Dispose();return;}
            Dashboard.ShowToolWindow(dialog, owner);
        }
    }
}
internal static class AutonomyForecast
{
    internal static double? ChargeHours(double capacityAh,double soc,double netChargeA)
    {
        if(capacityAh<=0 || soc<0 || soc>100 || netChargeA<=0)return null;
        return capacityAh*(100-soc)/100/netChargeA;
    }
    internal static string DescribeCharge(AutonomySettings settings,IDictionary<string,InverterSample> samples,out string explanation)
    {
        explanation="Оценка до 100% по ёмкости батареи и текущему чистому току заряда. К концу заряда ток обычно снижается: фактическое время может быть больше. Это не время завершения балансировки BMS.";
        InverterSample sample;
        if(JbdBleClient.Fresh(samples))samples.TryGetValue("JBMS",out sample);else samples.TryGetValue("HBAT",out sample);
        if(sample==null || DateTime.UtcNow-sample.TimeUtc>TimeSpan.FromSeconds(30) || sample.TimeUtc>DateTime.UtcNow.AddSeconds(5))return "До 100% · ожидаю данные";
        var soc=InverterCards.Read(samples,"HBAT",2);var charge=InverterCards.Read(samples,"HBAT",3);var discharge=InverterCards.Read(samples,"HBAT",4);
        if(!soc.HasValue || !charge.HasValue || !discharge.HasValue)return "До 100% · недостаточно данных";
        if(soc.Value==100)return "Батарея · 100%";
        var net=charge.Value-discharge.Value;
        if(net<=0)return "До 100% · нет заряда";
        var hours=JbdBleClient.Fresh(samples)?(double?)Math.Max(0,InverterCards.Read(samples,"JBMS",3).Value-InverterCards.Read(samples,"JBMS",2).Value)/net:ChargeHours(settings.CapacityAh,soc.Value,net);
        if(!hours.HasValue || double.IsNaN(hours.Value) || double.IsInfinity(hours.Value))return "До 100% · недостаточно данных";
        explanation=(JbdBleClient.Fresh(samples)?"По остаточной и полной ёмкости JBD напрямую. ":"")+"При текущем чистом токе "+net.ToString("0.##")+" А, ёмкости "+settings.CapacityAh.ToString("0.#")+" А·ч и заряде "+soc.Value.ToString("0.#")+"%. "+explanation;
        if(hours.Value>168)return "До 100% · более 7 суток";
        int minutes=Math.Max(5,(int)Math.Ceiling(hours.Value*60/5)*5);
        return "До 100% ≈ "+(minutes>=60?minutes/60+" ч ":"")+minutes%60+" мин";
    }
    internal static double? Hours(double capacityWh, double soc, double reserve, double drawW)
    {
        if (capacityWh <= 0 || soc < 0 || soc > 100 || reserve < 0 || reserve >= 100 || drawW <= 0) return null;
        return capacityWh * Math.Max(0,soc-reserve) / 100 / drawW;
    }
    internal static string Describe(AutonomySettings settings, IDictionary<string, InverterSample> samples, out string explanation)
    {
        explanation = "Нажмите, чтобы проверить ёмкость, резерв и параметры потерь инвертора.";
        if(JbdBleClient.Fresh(samples)){
            double remaining=InverterCards.Read(samples,"JBMS",2).Value,full=InverterCards.Read(samples,"JBMS",3).Value,current=InverterCards.Read(samples,"JBMS",1).Value;
            double available=Math.Max(0,remaining-full*settings.ReservePct/100);
            double directHours;
            if(current< -0.05){
                directHours=available/(-current);
                explanation="JBD напрямую: остаток "+remaining.ToString("0.00")+" А·ч, полная ёмкость "+full.ToString("0.00")+" А·ч, резерв "+settings.ReservePct+"%, чистый разряд "+(-current).ToString("0.00")+" А. Время = доступные А·ч / ток. Потери инвертора уже входят в ток батареи. При сохранении текущего разряда; это оценка, не гарантия.";
            }else{
                InverterSample output;var power=InverterCards.Read(samples,"HOP",3);
                if(!power.HasValue||!samples.TryGetValue("HOP",out output)||DateTime.UtcNow-output.TimeUtc>TimeSpan.FromSeconds(30))return "Автономность · ожидаю нагрузку";
                directHours=available*settings.NominalVoltage/(power.Value/(settings.EfficiencyPct/100)+settings.IdleWatts);
                explanation="Если питание батареи потребуется сейчас. Остаточная и полная ёмкость получены напрямую от JBD; расход оценён по нагрузке с КПД и собственным потреблением из настроек. Номинальное напряжение используется для перевода А·ч в Вт·ч.";
            }
            if(available==0)return "Автономность · достигнут резерв";
            if(directHours>168)return "Автономность · более 7 суток";
            int directMinutes=Math.Max(1,(int)Math.Floor(directHours*60/5)*5);
            return "Автономность ≈ "+(directMinutes>=60?directMinutes/60+" ч ":"")+directMinutes%60+" мин";
        }
        foreach(var command in new[]{"HBAT","HOP","HGRID"})
        {
            InverterSample sample;
            if (!samples.TryGetValue(command,out sample) || DateTime.UtcNow-sample.TimeUtc>TimeSpan.FromSeconds(30)) return "Автономность · ожидаю свежие данные";
        }
        var soc=InverterCards.Read(samples,"HBAT",2); var load=InverterCards.Read(samples,"HOP",3);
        var grid=InverterCards.Read(samples,"HGRID",0); var batteryV=InverterCards.Read(samples,"HBAT",1);
        var charge=InverterCards.Read(samples,"HBAT",3); var discharge=InverterCards.Read(samples,"HBAT",4);
        if (!soc.HasValue || !load.HasValue || !grid.HasValue || load.Value<0) return "Автономность · недостаточно данных";
        var pv=InverterCards.Read(samples,"HPV",2); InverterSample pvSample;
        bool solarAbsent=pv.HasValue && pv.Value==0 && samples.TryGetValue("HPV",out pvSample) && DateTime.UtcNow-pvSample.TimeUtc<TimeSpan.FromSeconds(100);
        bool measured=grid.Value<50 && solarAbsent && batteryV.HasValue && charge.HasValue && discharge.HasValue && discharge.Value>charge.Value;
        double draw = measured ? batteryV.Value*(discharge.Value-charge.Value) : load.Value/(settings.EfficiencyPct/100)+settings.IdleWatts;
        var hours=Hours(settings.CapacityAh*settings.NominalVoltage,soc.Value,settings.ReservePct,draw);
        if (!hours.HasValue) return "Автономность · недостаточно нагрузки";
        explanation = (grid.Value>=50 ? "Если город пропадёт сейчас. " : "При текущем разряде. ") + "До " + settings.ReservePct + "%: батарея " + (settings.CapacityAh*settings.NominalVoltage/1000).ToString("0.##") + " кВт·ч, заряд " + soc.Value + "%, нагрузка " + load.Value.ToString("0") + " Вт. " +
            (measured ? "Расход батареи измерен: " : "Расход батареи оценён с потерями (КПД и холостой ход пока допущения): ") + draw.ToString("0") + " Вт. Без будущей солнечной генерации. SOC по паспорту батареи: погрешность 5%. " + (settings.Confirmed ? "" : "* Паспорт батареи не подтверждён. ") + "Оценка меняется с нагрузкой; нажмите для настройки.";
        if(hours.Value==0) return "Автономность · достигнут резерв";
        if(hours.Value>168) return "Автономность · более 7 суток" + (settings.Confirmed ? "" : " *");
        int minutes=Math.Max(1,(int)Math.Floor(hours.Value*60/5)*5);
        return "Автономность ≈ " + (minutes>=60 ? minutes/60 + " ч " : "") + minutes%60 + " мин" + (settings.Confirmed ? "" : " *");
    }
    internal static int SelfTest()
    {
        var direct=new Dictionary<string,InverterSample>{{"JBMS",new InverterSample {Command="JBMS",Response="52.23 -4 36 100 36 11",TimeUtc=DateTime.UtcNow}}};string directExplanation;
        if(Describe(new AutonomySettings {CapacityAh=100,NominalVoltage=51.2,ReservePct=20,EfficiencyPct=90,IdleWatts=30},direct,out directExplanation)!="Автономность ≈ 4 ч 0 мин")return 10;
        direct["JBMS"].Response="52.23 10 50 100 50 11";if(DescribeCharge(new AutonomySettings {CapacityAh=999},direct,out directExplanation)!="До 100% ≈ 5 ч 0 мин")return 11;
        direct["JBMS"].TimeUtc=DateTime.UtcNow.AddMinutes(-1);
        direct["HBAT"]=new InverterSample {Command="HBAT",Response="(4 52 36 0 4",TimeUtc=DateTime.UtcNow};
        direct["HOP"]=new InverterSample {Command="HOP",Response="(230 50 200 180",TimeUtc=DateTime.UtcNow};
        direct["HGRID"]=new InverterSample {Command="HGRID",Response="(0 0",TimeUtc=DateTime.UtcNow};
        direct["HPV"]=new InverterSample {Command="HPV",Response="(0 0 0",TimeUtc=DateTime.UtcNow};
        var fallback=new AutonomySettings {CapacityAh=100,NominalVoltage=51.2,ReservePct=20,EfficiencyPct=90,IdleWatts=30,Confirmed=true};
        if(Describe(fallback,direct,out directExplanation)!="Автономность ≈ 3 ч 55 мин"||directExplanation.Contains("JBD напрямую"))return 12;
        direct["HBAT"].Response="(4 54 50 10 0";if(DescribeCharge(fallback,direct,out directExplanation)!="До 100% ≈ 5 ч 0 мин")return 13;
        direct["HBAT"].TimeUtc=DateTime.UtcNow.AddMinutes(-2);if(!DescribeCharge(fallback,direct,out directExplanation).Contains("ожидаю"))return 14;
        if(Math.Abs(ChargeHours(100,50,10).Value-5)>0.0001 || ChargeHours(100,50,0).HasValue || ChargeHours(100,101,10).HasValue)return 5;
        if (Math.Abs(Hours(5120,80,20,512).Value-6)>0.0001) return 1;
        if (Hours(5120,20,20,512).Value!=0 || Hours(5120,15,20,512).Value!=0) return 2;
        if (Hours(5120,80,20,0).HasValue || Hours(5120,101,20,512).HasValue) return 3;
        string explanation;
        if (!Describe(new AutonomySettings(),new Dictionary<string,InverterSample>(),out explanation).Contains("свежие")) return 4;
        return 0;
    }
}
