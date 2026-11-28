using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class ForecastPanel : Control
{
    private readonly string caption;
    private string value="Ожидаю данные",basis="Ожидаю показания";
    private readonly Font titleFont=new Font("Segoe UI",9);
    private readonly Font valueFont=new Font("Consolas",13,FontStyle.Bold);
    private readonly Font statusFont=new Font("Segoe UI",11);
    private readonly Font basisFont=new Font("Segoe UI",9);
    internal ForecastPanel(string title)
    {
        caption=title;Size=new Size(260,84);Margin=new Padding(0,0,8,8);TabStop=false;
        AccessibleRole=AccessibleRole.StaticText;BackColor=Theme.Background;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
    }
    internal void Present(string raw,string source,string explanation)
    {
        var next=ValueText(raw);
        if(value!=next||basis!=source){value=next;basis=source;AccessibleName=caption+": "+value+". "+basis;Invalidate();}
        if(AccessibleDescription!=explanation)AccessibleDescription=explanation;
    }
    internal static string ValueText(string raw)
    {
        foreach(var prefix in new[]{"Автономность","До 100%","Батарея"})
            if(raw.StartsWith(prefix,StringComparison.Ordinal)){raw=raw.Substring(prefix.Length).TrimStart(' ','·');break;}
        if(raw.Contains("ожидаю"))return "Ожидаю данные";
        return raw;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Theme.PaintSurface(e,this,12);
        var flags=TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics,caption,titleFont,new Rectangle(12,6,Width-24,22),Theme.Muted,flags);
        TextRenderer.DrawText(e.Graphics,value,value.StartsWith("≈")||value=="100%"?valueFont:statusFont,new Rectangle(12,26,Width-24,28),Theme.Text,flags);
        TextRenderer.DrawText(e.Graphics,basis,basisFont,new Rectangle(12,56,Width-24,22),Theme.Muted,flags);
    }
    internal static int RenderPreview(string path)
    {
        using(var root=new FlowLayoutPanel {Size=new Size(640,110),Padding=new Padding(8),BackColor=Theme.Background})
        {
            root.Controls.Add(new ForecastPanel("Автономность"));root.Controls.Add(new ForecastPanel("До полного заряда"));
            ((ForecastPanel)root.Controls[0]).Present("Автономность ≈ 4 ч 20 мин","RWB1 (SoT) · резерв · до 20%","Пример резервного источника");
            ((ForecastPanel)root.Controls[1]).Present("До 100% ≈ 1 ч 10 мин","JBD · текущий ток","Пример прямого источника");
            root.PerformLayout();using(var bitmap=new Bitmap(root.Width,root.Height)){root.DrawToBitmap(bitmap,new Rectangle(Point.Empty,root.Size));bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
        }return 0;
    }
    protected override void Dispose(bool disposing){if(disposing){titleFont.Dispose();valueFont.Dispose();statusFont.Dispose();basisFont.Dispose();}base.Dispose(disposing);}
}
