using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Theme
{
    internal static readonly Color Background = Color.FromArgb(17, 20, 27);
    internal static readonly Color Surface = Color.FromArgb(28, 33, 43);
    internal static readonly Color Raised = Color.FromArgb(40, 47, 60);
    internal static readonly Color Text = Color.FromArgb(237, 241, 248);
    internal static readonly Color Muted = Color.FromArgb(163, 176, 196);
    internal static readonly Color Accent = Color.FromArgb(107, 219, 217);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    internal static void ApplyCaption(IntPtr window)
    {
        const int immersiveDarkMode = 20, cornerPreference = 33, borderColor = 34, captionColor = 35, textColor = 36;
        SetAttribute(window, immersiveDarkMode, 1);
        SetAttribute(window, cornerPreference, 2);
        SetAttribute(window, borderColor, ColorTranslator.ToWin32(Raised));
        SetAttribute(window, captionColor, ColorTranslator.ToWin32(Background));
        SetAttribute(window, textColor, ColorTranslator.ToWin32(Text));
    }

    private static void SetAttribute(IntPtr window, int attribute, int value)
    {
        DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
    }

    internal static GraphicsPath Rounded(Rectangle rectangle, int radius)
    {
        var path = new GraphicsPath();
        int diameter = Math.Min(radius * 2, Math.Min(rectangle.Width, rectangle.Height));
        if (diameter <= 0) return path;
        path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static void Fill(Graphics graphics, Rectangle bounds, int radius, Color color)
    {
        using (var shape = Rounded(bounds, radius))
        using (var brush = new SolidBrush(color)) graphics.FillPath(brush, shape);
    }

    internal static void PaintSurface(PaintEventArgs e, Control control, int radius)
    {
        using (var background = new SolidBrush(control.Parent == null ? Background : control.Parent.BackColor))
            e.Graphics.FillRectangle(background, e.ClipRectangle);
        var previous = e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Fill(e.Graphics, control.ClientRectangle, radius, Surface);
        e.Graphics.SmoothingMode = previous;
    }

    internal static void Round(Control control, int radius)
    {
        Action update = () =>
        {
            if (control.Width <= 0 || control.Height <= 0) return;
            using (var shape = Rounded(control.ClientRectangle, radius))
            {
                var old = control.Region;
                control.Region = new Region(shape);
                if (old != null) old.Dispose();
            }
        };
        control.SizeChanged += delegate { update(); };
        update();
    }

    internal static void RenderPreview(Control control,string path)
    {
        control.CreateControl();control.PerformLayout();
        using(var bitmap=new Bitmap(control.Width,control.Height)){
            Action<Control,Point> paint=null;paint=delegate(Control item,Point location){
                if(item.Width<=0||item.Height<=0)return;
                using(var layer=new Bitmap(item.Width,item.Height)){
                    item.DrawToBitmap(layer,new Rectangle(Point.Empty,item.Size));
                    if(item is TextBoxBase||item is NumericUpDown)using(var g=Graphics.FromImage(layer)){g.Clear(item.BackColor);var number=item as NumericUpDown;var text=item as TextBox;string value=number!=null?number.Value.ToString("F"+number.DecimalPlaces):text!=null&&(text.UseSystemPasswordChar||text.PasswordChar!='\0')?new string('•',text.TextLength):item.Text;TextRenderer.DrawText(g,value,item.Font,new Rectangle(3,0,item.Width-6,item.Height),item.ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);}
                    using(var g=Graphics.FromImage(bitmap))g.DrawImageUnscaled(layer,location);
                }
                if(item is DataGridView||item is TextBoxBase||item is NumericUpDown)return;
                foreach(Control child in item.Controls)paint(child,new Point(location.X+child.Left,location.Y+child.Top));
            };paint(control,Point.Empty);bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    internal static void Inputs(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is TextBox || child is ComboBox || child is NumericUpDown)
            {
                var text=child as TextBox;if(text!=null)text.BorderStyle=BorderStyle.None;
                var number=child as NumericUpDown;if(number!=null)number.BorderStyle=BorderStyle.None;
                var combo=child as ComboBox;if(combo!=null)combo.FlatStyle=FlatStyle.Flat;
                child.BackColor = Raised;
                child.ForeColor = Text;
            }
            if (child is LinkLabel) ((LinkLabel)child).LinkColor = Accent;
            Inputs(child);
        }
    }
}

internal sealed class BufferedReadings : ListView
{
    private readonly Font numberFont=new Font("Consolas",10);
    private readonly ImageList rowHeight=new ImageList {ImageSize=new Size(1,30)};
    internal BufferedReadings() {
        DoubleBuffered=true;OwnerDraw=true;SmallImageList=rowHeight;ShowItemToolTips=true;HideSelection=false;
        DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e){using(var brush=new SolidBrush(Theme.Raised))e.Graphics.FillRectangle(brush,e.Bounds);TextRenderer.DrawText(e.Graphics,e.Header.Text,Font,Rectangle.Inflate(e.Bounds,-10,0),Theme.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);};
        DrawItem+=delegate {};
        DrawSubItem+=delegate(object sender,DrawListViewSubItemEventArgs e){using(var brush=new SolidBrush(e.Item.Selected?Theme.Raised:Theme.Surface))e.Graphics.FillRectangle(brush,e.Bounds);TextRenderer.DrawText(e.Graphics,e.SubItem.Text,e.ColumnIndex==1?numberFont:Font,Rectangle.Inflate(e.Bounds,-10,0),e.ColumnIndex==1?Theme.Accent:e.ColumnIndex==2?Theme.Muted:Theme.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);};
        SizeChanged+=delegate {if(Columns.Count==3){Columns[0].Width=Math.Max(140,(ClientSize.Width-145)/2);Columns[1].Width=Math.Max(120,ClientSize.Width-Columns[0].Width-145);Columns[2].Width=125;}};
    }
    protected override void Dispose(bool disposing){if(disposing){SmallImageList=null;rowHeight.Dispose();numberFont.Dispose();}base.Dispose(disposing);}
}

internal sealed class RoundedSidebar : TableLayoutPanel
{
    internal RoundedSidebar() { DoubleBuffered = true; ResizeRedraw = true; }
    protected override void OnPaintBackground(PaintEventArgs e) { Theme.PaintSurface(e, this, 17); }
}

internal sealed class RoundedToolbar : FlowLayoutPanel
{
    internal RoundedToolbar() { DoubleBuffered = true; ResizeRedraw = true; }
    protected override void OnPaintBackground(PaintEventArgs e) { Theme.PaintSurface(e, this, 16); }
}

internal sealed class ThemeButton : Button
{
    private bool primary;
    private bool hover;
    private bool pressed;

    internal bool PlusGlyph { get; set; }

    internal ThemeButton(bool primary)
    {
        this.primary = primary;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
        ResizeRedraw = true;
        DoubleBuffered = true;
    }

    internal void SetPrimary(bool value)
    {
        if (primary == value) return;
        primary = value;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (var background = new SolidBrush(Parent == null ? Theme.Background : Parent.BackColor))
            e.Graphics.FillRectangle(background, e.ClipRectangle);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var fill = !Enabled ? Theme.Surface : PlusGlyph ? Color.FromArgb(29, 57, 63) : primary ? Theme.Accent : Theme.Raised;
        if (Enabled && hover) fill = ControlPaint.Light(fill, pressed ? .05f : .18f);
        var shapeBounds = Rectangle.Inflate(ClientRectangle, -1, -1);
        Theme.Fill(e.Graphics, shapeBounds, 12, fill);
        if (Focused && ShowFocusCues)
        {
            using (var shape = Theme.Rounded(Rectangle.Inflate(ClientRectangle, -2, -2), 10))
            using (var pen = new Pen(primary ? Theme.Background : Theme.Accent)) e.Graphics.DrawPath(pen, shape);
        }
        var ink = !Enabled ? Theme.Muted : PlusGlyph ? Theme.Accent : primary ? Theme.Background : Theme.Text;
        var textBounds = ClientRectangle;
        if (PlusGlyph)
        {
            const int iconSize = 12, gap = 7;
            var textWidth = TextRenderer.MeasureText(Text, Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            var left = (Width - textWidth - gap - iconSize) / 2;
            var x = left + iconSize / 2f;
            var y = Height / 2f;
            using (var pen = new Pen(ink, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                e.Graphics.DrawLine(pen, x - 4, y, x + 4, y);
                e.Graphics.DrawLine(pen, x, y - 4, x, y + 4);
            }
            textBounds = Rectangle.FromLTRB(left + iconSize + gap, 0, Width - left, Height);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
}

internal sealed class LightSetting
{
    internal readonly int Hue, Saturation, Brightness;

    internal LightSetting(int hue, int saturation, int brightness)
    {
        Hue = Math.Max(0, Math.Min(359, hue));
        Saturation = Math.Max(0, Math.Min(100, saturation));
        Brightness = Math.Max(1, Math.Min(100, brightness));
    }

    internal static Color Preview(double hue, double saturation)
    {
        var second = saturation * (1 - Math.Abs(hue / 60 % 2 - 1));
        var offset = 1 - saturation;
        double[] rgb;
        switch ((int)(hue / 60) % 6)
        {
            case 0: rgb = new[] { saturation, second, 0.0 }; break;
            case 1: rgb = new[] { second, saturation, 0.0 }; break;
            case 2: rgb = new[] { 0.0, saturation, second }; break;
            case 3: rgb = new[] { 0.0, second, saturation }; break;
            case 4: rgb = new[] { second, 0.0, saturation }; break;
            default: rgb = new[] { saturation, 0.0, second }; break;
        }
        return Color.FromArgb((int)Math.Round(255 * (rgb[0] + offset)),
            (int)Math.Round(255 * (rgb[1] + offset)), (int)Math.Round(255 * (rgb[2] + offset)));
    }
}

internal sealed class LightWheel : Control
{
    private static readonly int[] Presets = { 0, 30, 60, 120, 180, 240, 300 };
    private Bitmap wheel;
    private int drag;
    private LightSetting value;
    private LightSetting initial;
    private readonly bool compact;
    private float CenterX { get { return Width * (compact ? .65f : .66f); } }
    private float CenterY { get { return (Height - (compact ? 34 : 46)) * .5f; } }
    private float Radius { get { return Math.Max(24, Math.Min((Height - (compact ? 57 : 84)) * .5f, Width * (compact ? .28f : .23f))); } }
    private float ArcRadius { get { return Radius + (compact ? 12 : 18); } }
    internal LightSetting Value { get { return value; } }
    internal bool Editing { get { return drag != 0 || !Same(value, initial); } }

    internal void UpdateFromDevice(LightSetting actual)
    {
        if (actual == null) return;
        bool keepDraft = Editing && !Same(value, actual);
        initial = actual;
        if (keepDraft || Same(value, actual)) return;
        value = actual;
        Invalidate();
    }

    internal static bool Same(LightSetting first, LightSetting second)
    {
        return first != null && second != null && first.Hue == second.Hue &&
            first.Saturation == second.Saturation && first.Brightness == second.Brightness;
    }

    internal LightWheel(LightSetting initial, bool compact = false, LightSetting draft = null)
    {
        this.initial = initial;
        value = draft ?? initial;
        this.compact = compact;
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = true;
        AccessibleName = "Цвет и яркость ленты";
        Cursor = Cursors.Hand;
        BackColor = Theme.Background;
        SetStyle(ControlStyles.Selectable, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Fill(graphics, ClientRectangle, compact ? 14 : 22, Theme.Surface);
        var diameter = (int)(Radius * 2);
        if (wheel == null || wheel.Width != diameter)
        {
            if (wheel != null) wheel.Dispose();
            wheel = new Bitmap(diameter, diameter);
            var center = diameter / 2.0;
            for (int y = 0; y < diameter; y++)
                for (int x = 0; x < diameter; x++)
                {
                    var dx = (x + .5 - center) / center;
                    var dy = (y + .5 - center) / center;
                    var saturation = Math.Sqrt(dx * dx + dy * dy);
                    if (saturation <= 1) wheel.SetPixel(x, y, LightSetting.Preview(Angle(dx, dy), saturation));
                }
        }
        graphics.DrawImageUnscaled(wheel, (int)(CenterX - Radius), (int)(CenterY - Radius));
        var arc = new RectangleF(CenterX - ArcRadius, CenterY - ArcRadius, ArcRadius * 2, ArcRadius * 2);
        using (var track = new Pen(Theme.Raised, compact ? 5 : 8) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        using (var active = new Pen(Theme.Accent, compact ? 5 : 8) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            graphics.DrawArc(track, arc, 125, 110);
            graphics.DrawArc(active, arc, 125, 110 * value.Brightness / 100f);
        }
        float markerAngle = 125 + 110 * value.Brightness / 100f;
        DrawMarker(graphics, markerAngle, ArcRadius, Theme.Accent);
        DrawMarker(graphics, value.Hue, Radius * value.Saturation / 100f, LightSetting.Preview(value.Hue, value.Saturation / 100.0));
        using (var caption = new Font("Segoe UI", compact ? 8 : 10))
        using (var large = new Font("Segoe UI", compact ? 17 : 31, FontStyle.Bold))
        using (var muted = new SolidBrush(Theme.Muted))
        using (var ink = new SolidBrush(Theme.Text))
        {
            graphics.DrawString("Яркость", caption, muted, compact ? 11 : 23, CenterY - 33);
            graphics.DrawString(value.Brightness + "%", large, ink, compact ? 8 : 18, CenterY - 11);
        }
        for (int index = 0; index < Presets.Length; index++)
        {
            var location = Swatch(index);
            var radius = compact ? 7 : 11;
            using (var brush = new SolidBrush(LightSetting.Preview(Presets[index], 1)))
                graphics.FillEllipse(brush, location.X - radius, location.Y - radius, radius * 2, radius * 2);
        }
    }

    private void DrawMarker(Graphics graphics, double angle, float distance, Color color)
    {
        double radians = angle * Math.PI / 180;
        var x = CenterX + (float)Math.Cos(radians) * distance;
        var y = CenterY + (float)Math.Sin(radians) * distance;
        var radius = compact ? 5 : 7;
        using (var fill = new SolidBrush(color)) graphics.FillEllipse(fill, x - radius, y - radius, radius * 2, radius * 2);
        using (var outline = new Pen(Color.White, compact ? 2 : 3)) graphics.DrawEllipse(outline, x - radius, y - radius, radius * 2, radius * 2);
    }

    private PointF Swatch(int index)
    {
        return new PointF(Width / 2f + (index - 3) * Math.Min(compact ? 28 : 46, Width / 9), Height - (compact ? 15 : 22));
    }

    private static double Angle(double x, double y) { return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        for (int i = 0; i < Presets.Length; i++)
        {
            var dot = Swatch(i);
            var hit = compact ? 10 : 13;
            if (Math.Abs(e.X - dot.X) <= hit && Math.Abs(e.Y - dot.Y) <= hit)
            {
                value = new LightSetting(Presets[i], 100, value.Brightness);
                Invalidate();
                return;
            }
        }
        double x = e.X - CenterX, y = e.Y - CenterY;
        var distance = Math.Sqrt(x * x + y * y);
        var angle = Angle(x, y);
        if (distance <= Radius + 4) drag = 1;
        else if (Math.Abs(distance - ArcRadius) <= 12 && angle >= 115 && angle <= 245) drag = 2;
        if (drag == 0) return;
        Capture = true;
        UpdateValue(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (drag != 0) UpdateValue(e.Location); }
    protected override void OnMouseUp(MouseEventArgs e) { drag = 0; Capture = false; base.OnMouseUp(e); }
    protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) drag = 0; base.OnMouseCaptureChanged(e); }
    protected override bool IsInputKey(Keys keyData) { return (keyData & Keys.KeyCode) >= Keys.Left && (keyData & Keys.KeyCode) <= Keys.Down || base.IsInputKey(keyData); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Left: value = new LightSetting((value.Hue + 355) % 360, value.Saturation, value.Brightness); break;
            case Keys.Right: value = new LightSetting((value.Hue + 5) % 360, value.Saturation, value.Brightness); break;
            case Keys.Up: value = new LightSetting(value.Hue, value.Saturation, value.Brightness + 1); break;
            case Keys.Down: value = new LightSetting(value.Hue, value.Saturation, value.Brightness - 1); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
        Invalidate();
    }

    private void UpdateValue(Point point)
    {
        double x = point.X - CenterX, y = point.Y - CenterY;
        var angle = Angle(x, y);
        value = drag == 1
            ? new LightSetting((int)Math.Round(angle) % 360, (int)Math.Round(100 * Math.Sqrt(x * x + y * y) / Radius), value.Brightness)
            : new LightSetting(value.Hue, value.Saturation, (int)Math.Round((angle - 125) * 100 / 110));
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && wheel != null) wheel.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class EnergyGauge : Control
{
    private string value;
    internal void UpdateValue(string next)
    {
        if (value == next) return;
        value = next;
        AccessibleName = "Сегодня, кВт·ч. " + value;
        Invalidate();
    }
    internal EnergyGauge(string value)
    {
        this.value = value;
        Height = 176;
        MinimumSize = new Size(0, 176);
        Dock = DockStyle.Fill;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "Сегодня, кВт·ч. " + value;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Fill(graphics, ClientRectangle, 22, Theme.Surface);
        var circle = new RectangleF(Width / 2f - 71, 14, 142, 142);
        using (var track = new Pen(Theme.Accent, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        using (var accent = new SolidBrush(Theme.Text))
        using (var muted = new SolidBrush(Theme.Muted))
        using (var large = new Font("Segoe UI", 28, FontStyle.Bold))
        using (var small = new Font("Segoe UI", 10))
        using (var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            graphics.DrawArc(track, circle, 135, 270);
            graphics.DrawString(value, large, accent, new PointF(Width / 2f, 77), center);
            graphics.DrawString("Сегодня · кВт·ч", small, muted, new PointF(Width / 2f, 126), center);
            graphics.DrawString("По замерам Tuya Desk", small, muted, new PointF(Width / 2f, Height - 13), center);
        }
    }
}

internal sealed class EnergyHistory
{
    private readonly Dictionary<string, Sample> previous = new Dictionary<string, Sample>();
    internal readonly Dictionary<string, Dictionary<string, double>> Days;

    internal EnergyHistory(Dictionary<string, Dictionary<string, double>> days) { Days = days; }

    internal bool Observe(string id, double watts, DateTimeOffset at)
    {
        if (double.IsNaN(watts) || double.IsInfinity(watts) || watts < 0) return false;
        Sample last;
        previous.TryGetValue(id, out last);
        previous[id] = new Sample { At = at, Watts = watts };
        if (last == null || at <= last.At || at - last.At > TimeSpan.FromSeconds(75)) return false;
        Dictionary<string, double> days;
        if (!Days.TryGetValue(id, out days)) Days[id] = days = new Dictionary<string, double>();
        var start = last.At;
        var average = (last.Watts + watts) / 2;
        while (start < at)
        {
            var boundary = new DateTimeOffset(start.LocalDateTime.Date.AddDays(1));
            var stop = boundary < at ? boundary : at;
            string day = Day(start.LocalDateTime);
            double total;
            days.TryGetValue(day, out total);
            days[day] = total + average * (stop - start).TotalHours / 1000;
            start = stop;
        }
        return true;
    }

    internal static string Day(DateTime date) { return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
    private sealed class Sample { internal DateTimeOffset At; internal double Watts; }
}

internal sealed class ThemeCheckBox : CheckBox
{
    internal ThemeCheckBox(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
    public override Size GetPreferredSize(Size proposedSize){var text=TextRenderer.MeasureText(Text,Font);return new Size(text.Width+24,Math.Max(20,text.Height+4));}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(Parent==null?Theme.Background:Parent.BackColor);
        var mark=new Rectangle(0,(Height-12)/2,12,12);
        using(var brush=new SolidBrush(Checked?Theme.Accent:Theme.Raised))e.Graphics.FillRectangle(brush,mark);
        if(Checked)using(var pen=new Pen(Theme.Background,1.5f))e.Graphics.DrawLines(pen,new[]{new Point(mark.X+2,mark.Y+6),new Point(mark.X+5,mark.Y+9),new Point(mark.X+10,mark.Y+3)});
        TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(18,0,Math.Max(0,Width-18),Height),Enabled?ForeColor:Theme.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak);
        if(Focused&&ShowFocusCues)using(var pen=new Pen(Theme.Accent))e.Graphics.DrawLine(pen,18,Height-1,Width-1,Height-1);
    }
}
