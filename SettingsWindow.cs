using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal sealed class SettingsWindow : Form
{
    private readonly Panel body=new Panel {Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(8)};
    private readonly Dictionary<string,Form> pages=new Dictionary<string,Form>();
    private readonly Dictionary<string,Action<IWin32Window>> actions;
    private readonly Dictionary<string,ThemeButton> buttons=new Dictionary<string,ThemeButton>();
    private string selected;
    internal SettingsWindow(Dictionary<string,Action<IWin32Window>> sections,string initial)
    {
        actions=sections;Text="Tuya Desk · настройки";ClientSize=new Size(850,730);MinimumSize=new Size(700,500);
        BackColor=Theme.Background;ForeColor=Theme.Text;Font=new Font("Segoe UI",10);
        var navigation=new FlowLayoutPanel {Dock=DockStyle.Left,Width=165,Padding=new Padding(12),FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,BackColor=Theme.Surface};
        foreach(var pair in sections){string name=pair.Key;var button=(ThemeButton)Dashboard.ButtonFor(name);button.Width=135;button.AutoSize=false;button.Height=36;button.Click+=delegate {SelectSection(name);};buttons.Add(name,button);navigation.Controls.Add(button);}
        var hint=new Label {Text="Изменения применяются кнопкой сохранения в разделе.",ForeColor=Theme.Muted,AutoSize=true,MaximumSize=new Size(135,0),Margin=new Padding(0,16,0,0)};navigation.Controls.Add(hint);
        Controls.Add(body);Controls.Add(navigation);
        Shown+=delegate {Theme.ApplyCaption(Handle);SelectSection(actions.ContainsKey(initial)?initial:"Функции");};
        FormClosed+=delegate {foreach(var page in new List<Form>(pages.Values))if(!page.IsDisposed)page.Dispose();};
    }
    internal void SelectSection(string name)
    {
        selected=name;
        foreach(var pair in buttons)pair.Value.SetPrimary(pair.Key==name);
        for(int i=body.Controls.Count-1;i>=0;i--){var control=body.Controls[i];if(control is Form)control.Hide();else control.Dispose();}
        Form page;
        if(pages.TryGetValue(name,out page)&&!page.IsDisposed){page.Show();page.BringToFront();return;}
        actions[name](this);
    }
    internal void Attach(Form form)
    {
        var name=selected;var size=form.ClientSize;
        if(form.Visible)form.Hide();
        form.TopLevel=false;form.FormBorderStyle=FormBorderStyle.None;form.MinimumSize=Size.Empty;
        form.ClientSize=size;form.Location=new Point(8,8);form.Anchor=AnchorStyles.Top|AnchorStyles.Left;
        pages[name]=form;body.Controls.Add(form);
        if(form.Text=="Настройка уведомлений")form.Dock=DockStyle.Fill;
        form.FormClosed+=delegate {
            pages.Remove(name);
            if(IsDisposed||Disposing||selected!=name)return;
            var message=new Label {Text="Настройки сохранены.",AutoSize=true,ForeColor=Theme.Accent,Location=new Point(18,20)};
            var reopen=Dashboard.ButtonFor("Открыть раздел");reopen.Location=new Point(18,55);reopen.Click+=delegate {message.Dispose();reopen.Dispose();SelectSection(name);};
            body.Controls.Add(message);body.Controls.Add(reopen);message.BringToFront();reopen.BringToFront();
        };
        form.Show();
    }
    internal static int SelfTest()
    {
        using(var hub=new SettingsWindow(new Dictionary<string,Action<IWin32Window>>{{"Функции",owner=>{var f=new Form {ClientSize=new Size(300,200)};((SettingsWindow)owner).Attach(f);}}},"Функции"))
        {
            hub.SelectSection("Функции");
            var page=hub.pages["Функции"];if(page.TopLevel||page.Parent!=hub.body)return 1;
            hub.SelectSection("Функции");if(hub.pages.Count!=1)return 2;
            page.Close();hub.SelectSection("Функции");if(hub.pages["Функции"]==page)return 3;
        }
        return 0;
    }
}
