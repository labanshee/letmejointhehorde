namespace Latchkey.App;

/// <summary>One button on a floating bar.</summary>
internal readonly record struct BarButton(string Id, string Label, bool Enabled);

/// <summary>
/// A small window that floats over the game. It never takes the keyboard and
/// never becomes the active window, so pressing its buttons leaves the game
/// in front. It has no child controls (those would take focus): text and
/// buttons are drawn by hand and clicks are matched against the drawn
/// buttons. Its place and size are set from outside, in screen pixels.
/// </summary>
internal sealed class FloatBar : Form
{
    private static readonly Color Back = Color.FromArgb(28, 30, 38), Edge = Color.FromArgb(232, 164, 44),
        TitleColour = Color.White, BodyColour = Color.FromArgb(226, 228, 234), NoticeColour = Color.FromArgb(255, 196, 92),
        ButtonBack = Color.FromArgb(62, 68, 86), ButtonHot = Color.FromArgb(86, 96, 124), ButtonDown = Color.FromArgb(232, 164, 44),
        ButtonText = Color.White, ButtonOff = Color.FromArgb(120, 124, 136), ButtonOffBack = Color.FromArgb(42, 45, 56);

    private readonly bool buttonsBeside;
    private readonly List<(Rectangle Where, BarButton Button)> drawn = new();
    private string title = "", body = "", notice = "";
    private IReadOnlyList<BarButton> buttons = Array.Empty<BarButton>();
    private float scale = 1f;
    private Font? plain, bold;
    private float fontsFor;
    private string hot = "", down = "";

    /// <summary>A button was pressed; the argument is its Id.</summary>
    public event Action<string>? Pressed;

    /// <param name="buttonsBeside">True: buttons sit to the right of the title (a low bar). False: buttons are in rows along the bottom.</param>
    public FloatBar(bool buttonsBeside)
    {
        this.buttonsBeside = buttonsBeside;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        ControlBox = false;
        BackColor = Back;
        Text = "Latchkey";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            // never activated, always on top, not in the taskbar or Alt+Tab
            p.ExStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW;
            return p;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE)
        {
            m.Result = new IntPtr(Native.MA_NOACTIVATE); // a click on the bar must not take the game out of the front
            return;
        }
        base.WndProc(ref m);
    }

    /// <summary>The bar is sized by the program itself, so Windows' own rescaling for another monitor is not wanted.</summary>
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        e.Cancel = true;
    }

    public void SetContent(string newTitle, string newBody, string newNotice, IReadOnlyList<BarButton> newButtons)
    {
        if (newTitle == title && newBody == body && newNotice == notice && newButtons.SequenceEqual(buttons)) return;
        title = newTitle;
        body = newBody;
        notice = newNotice;
        buttons = newButtons.ToList();
        Invalidate();
    }

    /// <summary>Puts the bar at a place on the screen (real pixels) without activating it, and keeps it above other windows.</summary>
    public void Place(Rectangle bounds, float newScale)
    {
        if (Math.Abs(newScale - scale) > 0.001f)
        {
            scale = newScale;
            Invalidate();
        }
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height, Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    public void ShowBar(bool show)
    {
        if (Visible != show) Visible = show;
    }

    private int S(float pixels) => (int)Math.Round(pixels * scale);

    private void MakeFonts()
    {
        if (plain != null && bold != null && fontsFor == scale) return;
        plain?.Dispose();
        bold?.Dispose();
        plain = new Font("Segoe UI", 13f * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        bold = new Font("Segoe UI", 14f * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        fontsFor = scale;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        MakeFonts();
        Graphics g = e.Graphics;
        Rectangle all = ClientRectangle;
        g.Clear(Back);
        using (var pen = new Pen(Edge, Math.Max(1, S(2))))
            g.DrawRectangle(pen, pen.Width / 2, pen.Width / 2, all.Width - pen.Width, all.Height - pen.Width);

        int pad = S(9), gap = S(6), buttonHeight = S(26), titleHeight = S(22);
        var inner = Rectangle.Inflate(all, -pad, -pad);
        const TextFormatFlags oneLine = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        const TextFormatFlags wrapped = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        // where the buttons go
        drawn.Clear();
        var widths = buttons.Select(b => TextRenderer.MeasureText(g, b.Label, plain!, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + S(20)).ToList();
        int titleRight = inner.Right, textBottom = inner.Bottom;
        if (buttonsBeside)
        {
            int x = inner.Right;
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                x -= widths[i];
                drawn.Add((new Rectangle(x, inner.Top, widths[i], buttonHeight), buttons[i]));
                x -= gap;
            }
            titleRight = x;
            titleHeight = buttonHeight;
        }
        else if (buttons.Count > 0)
        {
            // fill rows from the left, then stand the rows on the bottom edge
            var rows = new List<List<int>> { new() };
            int used = 0;
            for (int i = 0; i < buttons.Count; i++)
            {
                if (rows[^1].Count > 0 && used + widths[i] > inner.Width) { rows.Add(new List<int>()); used = 0; }
                rows[^1].Add(i);
                used += widths[i] + gap;
            }
            int y = inner.Bottom - rows.Count * buttonHeight - (rows.Count - 1) * gap;
            textBottom = y - gap;
            foreach (List<int> row in rows)
            {
                int x = inner.Left;
                foreach (int i in row)
                {
                    drawn.Add((new Rectangle(x, y, widths[i], buttonHeight), buttons[i]));
                    x += widths[i] + gap;
                }
                y += buttonHeight + gap;
            }
        }

        // title, then the body, then the notice in another colour, as far as there is room
        TextRenderer.DrawText(g, title, bold!, new Rectangle(inner.Left, inner.Top, Math.Max(0, titleRight - inner.Left), titleHeight), TitleColour, oneLine);
        int top = inner.Top + titleHeight + S(3);
        if (body.Length > 0 && top < textBottom)
        {
            int wanted = TextRenderer.MeasureText(g, body, plain!, new Size(inner.Width, int.MaxValue), wrapped).Height;
            int height = Math.Min(wanted, textBottom - top);
            TextRenderer.DrawText(g, body, plain!, new Rectangle(inner.Left, top, inner.Width, height), BodyColour, wrapped);
            top += height + S(4);
        }
        if (notice.Length > 0 && top < textBottom)
            TextRenderer.DrawText(g, notice, plain!, new Rectangle(inner.Left, top, inner.Width, textBottom - top), NoticeColour, wrapped);

        foreach ((Rectangle where, BarButton button) in drawn)
        {
            Color fill = !button.Enabled ? ButtonOffBack : button.Id == down ? ButtonDown : button.Id == hot ? ButtonHot : ButtonBack;
            using (var brush = new SolidBrush(fill)) g.FillRectangle(brush, where);
            TextRenderer.DrawText(g, button.Label, plain!, where, button.Enabled ? ButtonText : ButtonOff,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    private string ButtonAt(Point p)
    {
        foreach ((Rectangle where, BarButton button) in drawn)
            if (button.Enabled && where.Contains(p)) return button.Id;
        return "";
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        string now = ButtonAt(e.Location);
        if (now != hot) { hot = now; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (hot.Length > 0 || down.Length > 0) { hot = ""; down = ""; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { down = ButtonAt(e.Location); Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        string pressed = e.Button == MouseButtons.Left && down.Length > 0 && ButtonAt(e.Location) == down ? down : "";
        if (down.Length > 0) { down = ""; Invalidate(); }
        base.OnMouseUp(e);
        if (pressed.Length > 0) Pressed?.Invoke(pressed);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            plain?.Dispose();
            bold?.Dispose();
        }
        base.Dispose(disposing);
    }
}
