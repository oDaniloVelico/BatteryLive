// Painel que abre ao clicar no widget: um cartao por aparelho, e o proprio cartao se enche ate o nivel da bateria.
// So existe enquanto esta aberto. Os timers param assim que a animacao de abertura ou a leitura terminam.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Cores do widget, do painel e do menu
class Theme
{
    public Color Back, Card, Hover, Line, Text, Dim, Blue, Red, Gray;
    public float Tint;    // quanto da cor do nivel entra no fundo do cartao
    public bool Light;

    public static Theme Now()
    {
        if (SystemInformation.HighContrast) return Contrast();
        return Make(TrayApp.LightTaskbar());
    }

    public static Theme Make(bool light)
    {
        Theme t = new Theme();
        t.Light = light;
        t.Red = light ? Color.FromArgb(215, 50, 50) : Color.FromArgb(242, 96, 96);
        if (light)
        {
            t.Back = Color.FromArgb(238, 238, 238); t.Card = Color.White; t.Hover = Color.FromArgb(224, 224, 224); t.Line = Color.FromArgb(208, 208, 208);
            t.Text = Color.FromArgb(26, 26, 26); t.Dim = Color.FromArgb(84, 84, 84);
            t.Blue = Color.FromArgb(0, 103, 192); t.Gray = Color.FromArgb(108, 108, 108); t.Tint = 0.20f;
        }
        else
        {
            t.Back = Color.FromArgb(44, 44, 44); t.Card = Color.FromArgb(56, 56, 56); t.Hover = Color.FromArgb(66, 66, 66); t.Line = Color.FromArgb(72, 72, 72);
            t.Text = Color.White; t.Dim = Color.FromArgb(206, 206, 206);
            t.Blue = Color.FromArgb(96, 165, 250); t.Gray = Color.FromArgb(150, 150, 150); t.Tint = 0.28f;
        }
        return t;
    }

    static Theme Contrast()
    {
        Theme t = new Theme();
        t.Back = t.Card = SystemColors.Window; t.Line = t.Text = t.Dim = SystemColors.WindowText; t.Hover = SystemColors.Window;
        t.Blue = t.Red = SystemColors.WindowText; t.Gray = SystemColors.GrayText;
        t.Light = SystemColors.Window.GetBrightness() > 0.5f;
        return t;
    }

    public static Color Mix(Color a, Color b, float f)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * f), (int)(a.G + (b.G - a.G) * f), (int)(a.B + (b.B - a.B) * f));
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    // Cantos, borda e sombra do Windows 11. false = Windows 10, que nao tem (a janela desenha a propria borda).
    public bool Dress(IntPtr h)
    {
        int round = 2, line = ColorTranslator.ToWin32(Line);
        if (DwmSetWindowAttribute(h, 33, ref round, 4) != 0) return false; // DWMWA_WINDOW_CORNER_PREFERENCE
        DwmSetWindowAttribute(h, 34, ref line, 4);                         // DWMWA_BORDER_COLOR
        return true;
    }

    // Fonte de icones do Windows 11, ou a do Windows 10 (mesmos codigos)
    public static Font Icons(float px)
    {
        Font f = new Font("Segoe Fluent Icons", px, GraphicsUnit.Pixel);
        if (f.Name == "Segoe Fluent Icons") return f;
        f.Dispose();
        return new Font("Segoe MDL2 Assets", px, GraphicsUnit.Pixel);
    }

    // O usuario pode ter desligado os efeitos de animacao do Windows
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint p, out bool val, uint ini);
    public static bool Motion() { bool on; return !SystemParametersInfo(0x1042, 0, out on, 0) || on; } // SPI_GETCLIENTAREAANIMATION
}

class IconButton : Button
{
    readonly string glyph;
    readonly Font icons;
    public Theme Colors;
    public float Angle;
    bool hover, down;

    public IconButton(string glyph, string name, Font icons)
    {
        this.glyph = glyph; this.icons = icons;
        AccessibleName = name;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Colors.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        float k = Height / 40f;
        using (GraphicsPath p = Widget.RoundRect(2 * k, 2 * k, Width - 4 * k, Height - 4 * k, 5 * k))
        {
            if (hover || down) using (SolidBrush b = new SolidBrush(down ? Colors.Line : Colors.Hover)) g.FillPath(b, p);
            if (Focused && ShowFocusCues) using (Pen pen = new Pen(Colors.Text, 2 * k)) g.DrawPath(pen, p);
        }
        using (StringFormat f = new StringFormat(StringFormat.GenericTypographic))
        using (SolidBrush b = new SolidBrush(Colors.Text))
        {
            f.Alignment = f.LineAlignment = StringAlignment.Center;
            g.TranslateTransform(Width / 2f, Height / 2f);
            g.RotateTransform(Angle);
            g.DrawString(glyph, icons, b, 0, 0, f);
        }
    }
}

class Flyout : Form
{
    const int W = 344, PAD = 16, HEAD = 68, CARD = 76, GAP = 8, EMPTY = 92;

    readonly float k;
    readonly Theme t;
    readonly Rectangle anchor;
    readonly Font title, name, small, big, unit, icons;
    readonly IconButton refresh, options;
    readonly ToolTip tips = new ToolTip();
    readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer();
    readonly bool motion = Theme.Motion();
    readonly int born = Environment.TickCount;
    bool ownBorder, busy;
    List<WidgetItem> items = new List<WidgetItem>();
    string status = "";
    Point target;

    public Action RefreshClicked;

    public Flyout(Theme theme, ContextMenuStrip menu, Rectangle anchor)
    {
        t = theme; this.anchor = anchor;
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
        Text = "Bateria";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false; TopMost = true; DoubleBuffered = true; KeyPreview = true;
        BackColor = t.Back;

        title = Px("Segoe UI Semibold", 18); name = Px("Segoe UI Semibold", 14); small = Px("Segoe UI", 12);
        big = Px("Segoe UI Semibold", 28); unit = Px("Segoe UI Semibold", 15); icons = Theme.Icons(16 * k);

        refresh = Add("\uE72C", "Atualizar agora", 0);
        options = Add("\uE713", "Op\u00e7\u00f5es", 1);
        refresh.Click += delegate { if (RefreshClicked != null) RefreshClicked(); };
        options.Click += delegate { menu.Show(options, new Point(options.Width, options.Height), ToolStripDropDownDirection.BelowLeft); };

        anim.Interval = 15;
        anim.Tick += delegate { Step(); };
        Deactivate += delegate { if (IsHandleCreated) BeginInvoke(new Action(Close)); }; // clicou fora
    }

    Font Px(string family, float px) { return new Font(family, px * k, GraphicsUnit.Pixel); }

    IconButton Add(string glyph, string label, int pos)
    {
        IconButton b = new IconButton(glyph, label, icons);
        b.Colors = t;
        b.SetBounds((int)((W - PAD + 8 - 40 * (2 - pos)) * k), (int)(PAD * k), (int)(40 * k), (int)(40 * k));
        tips.SetToolTip(b, label);
        Controls.Add(b);
        return b;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x80;           // TOOLWINDOW: fora do Alt+Tab
            cp.ClassStyle |= 0x00020000;  // DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ownBorder = !t.Dress(Handle); }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == Keys.Escape) { Close(); return true; }
        if (key == Keys.F5) { refresh.PerformClick(); return true; }
        return base.ProcessCmdKey(ref msg, key);
    }

    // Chamado ao abrir e a cada leitura nova
    public void SetData(List<WidgetItem> its, string stamp, bool reading)
    {
        items = its; busy = reading;
        status = reading ? "Lendo os aparelhos..." : stamp;
        float h = HEAD + PAD + (items.Count == 0 ? EMPTY : items.Count * (CARD + GAP) - GAP);
        Size = new Size((int)(W * k), (int)(h * k));
        target = Where(anchor, Size, Screen.FromRectangle(anchor).WorkingArea, (int)(12 * k));

        string all = "";
        foreach (WidgetItem i in items) all += i.Name + ", " + Widget.TextOf(i) + ", " + i.Status + ". ";
        AccessibleName = "Bateria"; AccessibleDescription = all; // para leitores de tela

        Step();
        Invalidate();
    }

    // Centralizado no widget, encostado na barra de tarefas (embaixo ou em cima) e sempre dentro da tela
    public static Point Where(Rectangle anchor, Size size, Rectangle area, int gap)
    {
        int x = anchor.Left + anchor.Width / 2 - size.Width / 2;
        x = Math.Max(area.Left + gap, Math.Min(x, area.Right - gap - size.Width));
        bool below = anchor.Top + anchor.Height / 2 > area.Top + area.Height / 2;
        int y = below ? Math.Min(area.Bottom, anchor.Top) - gap - size.Height : Math.Max(area.Top, anchor.Bottom) + gap;
        y = Math.Max(area.Top + gap, Math.Min(y, area.Bottom - gap - size.Height));
        return new Point(x, y);
    }

    static float Ease(int ms, int total)
    {
        float p = Math.Min(1f, Math.Max(0, ms) / (float)total);
        return 1 - (1 - p) * (1 - p) * (1 - p);
    }

    // Um quadro: desliza ao abrir, enche os cartoes e gira o icone enquanto le
    void Step()
    {
        int ms = motion ? Environment.TickCount - born : 100000;
        Location = new Point(target.X, target.Y + (int)((1 - Ease(ms, 180)) * 14 * k));
        bool opening = ms < 500;
        if (opening) Invalidate();
        float angle = busy && motion ? ms * 0.36f % 360 : 0;
        if (refresh.Angle != angle) { refresh.Angle = angle; refresh.Invalidate(); }
        anim.Enabled = opening || (busy && motion);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(t.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Say(g, "Bateria", title, t.Text, PAD, PAD - 1, 180);
        Say(g, status, small, t.Dim, PAD, PAD + 23, 210);

        if (items.Count == 0)
        {
            Say(g, "Nenhum aparelho encontrado", name, t.Text, PAD, HEAD + 18, W - 2 * PAD);
            Say(g, "Ligue o mouse ou o fone e atualize.", small, t.Dim, PAD, HEAD + 40, W - 2 * PAD);
        }
        float grow = motion ? Ease(Environment.TickCount - born, 500) : 1;
        float y = HEAD;
        foreach (WidgetItem it in items) { Card(g, it, y, grow); y += CARD + GAP; }

        if (ownBorder) using (Pen p = new Pen(t.Line)) g.DrawRectangle(p, 0.5f, 0.5f, Width - 1, Height - 1);
    }

    void Card(Graphics g, WidgetItem it, float y, float grow)
    {
        const float w = W - 2 * PAD;
        Color c = !it.Active ? t.Gray : it.Low ? t.Red : t.Blue;
        RectangleF r = Rectangle.Round(new RectangleF(PAD * k, y * k, w * k, CARD * k));
        float level = Math.Max(0, Math.Min(100, it.Pct)) / 100f * grow;

        using (GraphicsPath p = Widget.RoundRect(r.X, r.Y, r.Width, r.Height, 8 * k))
        {
            // Sempre pinta o cartao inteiro e limita por um retangulo reto: os cantos redondos continuam suaves
            float bar = (float)Math.Round(4 * k), foot = r.Bottom - bar, edge = (float)Math.Round(r.Width * level);
            GraphicsState s = g.Save();
            using (SolidBrush b = new SolidBrush(t.Card)) g.FillPath(b, p);
            Part(g, p, new RectangleF(r.X, foot, r.Width, bar), Theme.Mix(t.Card, t.Gray, 0.35f));
            if (edge >= 1)
            {
                RectangleF full = new RectangleF(r.X - 1, r.Y, edge + 2, r.Height);
                using (LinearGradientBrush b = new LinearGradientBrush(full, Theme.Mix(t.Card, c, t.Tint), Theme.Mix(t.Card, c, t.Tint * 0.3f), 0f)) // fraco no fim: a borda passa por tras do numero
                {
                    g.SetClip(new RectangleF(r.X, r.Y, edge, r.Height - bar));
                    g.FillPath(b, p);
                }
                Part(g, p, new RectangleF(r.X, foot, edge, bar), c); // a mesma medida em cor cheia, na base
            }
            g.Restore(s);
            if (t.Tint == 0) using (Pen pen = new Pen(t.Line)) g.DrawPath(pen, p); // alto contraste
        }

        Color ink = it.Active ? t.Text : t.Dim;
        Widget.DrawGlyph(g, it.Kind, it.Active ? c : t.Dim, r.X + 15 * k, r.Y + 23 * k, k * 1.5f);

        // numero a direita, com o % menor; o raio vem antes dele
        string n = it.Pct > 0 ? it.Pct.ToString() : "--";
        StringFormat f = StringFormat.GenericTypographic;
        float wu = it.Pct > 0 ? g.MeasureString("%", unit, 1000, f).Width + 1 * k : 0, wn = g.MeasureString(n, big, 1000, f).Width;
        float xn = r.Right - 16 * k - wu - wn;
        using (SolidBrush b = new SolidBrush(ink))
        {
            g.DrawString(n, big, b, xn, r.Y + 17 * k, f);
            if (it.Pct > 0) g.DrawString("%", unit, b, r.Right - 16 * k - wu + 1 * k, r.Y + 30.5f * k, f);
        }
        float left = xn / k;
        if (it.Charging) { left -= 17; Widget.DrawBolt(g, c, left * k, r.Y + 28 * k, k * 1.5f); }

        float room = left - 10 - (PAD + 56);
        Say(g, it.Name, name, ink, PAD + 56, y + 17, room);
        Say(g, it.Status, small, it.Active && it.Low && !t.Light ? Theme.Mix(t.Red, Color.White, 0.55f) : t.Dim, PAD + 56, y + 38, room);
    }

    static void Part(Graphics g, GraphicsPath p, RectangleF clip, Color c)
    {
        g.SetClip(clip);
        using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
    }

    void Say(Graphics g, string s, Font f, Color c, float x, float y, float width)
    {
        using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
        using (SolidBrush b = new SolidBrush(c))
        {
            sf.Trimming = StringTrimming.EllipsisCharacter;
            sf.FormatFlags |= StringFormatFlags.NoWrap;
            g.DrawString(s, f, b, new RectangleF(x * k, y * k, width * k, f.GetHeight(g) + 2 * k), sf);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            anim.Dispose(); tips.Dispose();
            title.Dispose(); name.Dispose(); small.Dispose(); big.Dispose(); unit.Dispose(); icons.Dispose();
        }
        base.Dispose(disposing);
    }
}

// Menu do botao direito com as mesmas cores do painel
class MenuLook : ToolStripProfessionalRenderer
{
    readonly Theme t;
    MenuLook(Theme theme) { t = theme; RoundedEdges = false; }

    public static void Attach(ContextMenuStrip m)
    {
        m.Opening += delegate { m.Renderer = new MenuLook(Theme.Now()); };
        m.Opened += delegate { ((MenuLook)m.Renderer).t.Dress(m.Handle); };
    }

    public static ToolStripMenuItem Item(string text, EventHandler click)
    {
        ToolStripMenuItem i = new ToolStripMenuItem(text, null, click);
        i.Padding = new Padding(0, 5, 0, 5);
        return i;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(t.Back); }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = Widget.RoundRect(4, 1, e.Item.Width - 8, e.Item.Height - 2, 4))
        using (SolidBrush b = new SolidBrush(t.Hover)) e.Graphics.FillPath(b, p);
        if (t.Tint == 0) using (Pen pen = new Pen(t.Line)) e.Graphics.DrawRectangle(pen, 4, 1, e.Item.Width - 9, e.Item.Height - 3);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = t.Text; base.OnRenderItemText(e); }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        using (Font f = Theme.Icons(e.ImageRectangle.Height * 0.8f))
            TextRenderer.DrawText(e.Graphics, "\uE73E", f, e.ImageRectangle, t.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using (Pen p = new Pen(t.Line)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
    }
}
