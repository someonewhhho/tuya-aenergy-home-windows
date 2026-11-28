using System;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class AppFeatures
{
    internal static AppFeatures Current=Load();
    internal static event Action Changed;
    public bool Bms {get;set;}
    public bool Inverter {get;set;}
    public bool TuyaPolling {get;set;}
    public bool Widget {get;set;}
    public bool Forecast {get;set;}
    public bool History {get;set;}
    public bool Graphs {get;set;}
    public bool Balance {get;set;}
    public bool Notifications {get;set;}
    public bool Solar {get;set;}
    private static Form window;
    public AppFeatures(){Inverter=TuyaPolling=Widget=Forecast=History=Graphs=Balance=Notifications=Solar=true;History=Graphs=false;Bms=false;Inverter=false;TuyaPolling=false;Solar=false;Widget=false;}
    private static string StorePath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data","features.json");}}
    private static AppFeatures Load()
    {
        try{if(File.Exists(StorePath))return new JavaScriptSerializer().Deserialize<AppFeatures>(File.ReadAllText(StorePath))??new AppFeatures();}
        catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(InvalidOperationException){}
        return new AppFeatures();
    }
    internal static void Edit(IWin32Window owner,string previewPath=null)
    {
        if(window!=null && !window.IsDisposed){if(owner is SettingsWindow)Dashboard.ShowToolWindow(window,owner);else window.Activate();return;}
        var form=new Form {Text="Функции приложения",ClientSize=new Size(550,530),BackColor=Theme.Background,ForeColor=Theme.Text,Font=new Font("Segoe UI",10),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false};window=form;
        var panel=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(18)};
        string[] names={"Опрос инвертора InvLoc","Автоопрос устройств Tuya / Roze","Виджет на панели задач / экране","Прогноз автономности","Запись истории на диск","Окно графиков","Схема баланса энергии","Всплывающие уведомления","Встроенный Solar of Things","Опрос батареи JBD напрямую (Bluetooth)"};
        var value=Current;bool[] flags={value.Inverter,value.TuyaPolling,value.Widget,value.Forecast,value.History,value.Graphs,value.Balance,value.Notifications,value.Solar,value.Bms};
        var boxes=new CheckBox[flags.Length];
        for(int i=0;i<flags.Length;i++){boxes[i]=new ThemeCheckBox {Text=names[i],Checked=flags[i],AutoSize=true,Margin=new Padding(0,0,0,10)};if(i!=4&&i!=5)panel.Controls.Add(boxes[i]);}
        panel.Controls.Add(new Label {Text="Отключение Solar закрывает встроенный браузер и освобождает его память. Отключение баланса закрывает его окно. Опрос и таймеры отключённых функций останавливаются. Записи истории в приложении нет.",ForeColor=Theme.Muted,AutoSize=true,MaximumSize=new Size(510,0),Margin=new Padding(0,8,0,12)});
        var save=Dashboard.ButtonFor("Применить");panel.Controls.Add(save);
        save.Click+=delegate {
            var next=new AppFeatures {Inverter=boxes[0].Checked,TuyaPolling=boxes[1].Checked,Widget=boxes[2].Checked,Forecast=boxes[3].Checked,History=false,Graphs=false,Balance=boxes[6].Checked,Notifications=boxes[7].Checked,Solar=boxes[8].Checked,Bms=boxes[9].Checked};
            try{Directory.CreateDirectory(Path.GetDirectoryName(StorePath));AppStorage.WriteText(StorePath,new JavaScriptSerializer().Serialize(next));}
            catch(Exception error){MessageBox.Show(form,error.Message,"Не удалось сохранить функции");return;}
            Current=next;if(Changed!=null)Changed();form.Close();
        };
        form.Controls.Add(panel);form.FormClosed+=delegate {window=null;};Theme.Inputs(form);if(previewPath!=null){form.FormBorderStyle=FormBorderStyle.None;form.CreateControl();form.PerformLayout();Theme.RenderPreview(panel,previewPath);form.Dispose();window=null;return;}Dashboard.ShowToolWindow(form,owner);
    }
}
