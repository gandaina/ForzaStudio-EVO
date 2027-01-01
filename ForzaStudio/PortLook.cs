namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Runtime.InteropServices;
    using System.Windows.Forms;

    // The look shared by the port windows (import and DLC package, into FM2 / FM3 / FM4 / FH1 / FH2; Dan 2027-01-01: the same
    // proportions, sizes and buttons in all of them, and a better look). Called once at the end of each window's constructor, after
    // ForzaTheme.Apply: boxes in a frame with the text centred, lists with a dark arrow, buttons with a readable disabled state and the
    // main actions filled, taller rows, dark scroll bars. Only how things are drawn: no command, text or event changes here.
    internal static class PortLook
    {
        private static readonly Color Frame = Color.FromArgb(70, 70, 76);
        private static readonly Color Field = Color.FromArgb(32, 32, 35);
        private static readonly Color Disabled = Color.FromArgb(112, 112, 117);
        private static readonly Color DisabledBack = Color.FromArgb(28, 28, 30);

        public static Color Accent(ForzaGame game)
        {
            switch (game)
            {
                case ForzaGame.Motorsport2: return Color.FromArgb(200, 70, 60);
                case ForzaGame.Motorsport3: return Color.FromArgb(214, 170, 40);
                case ForzaGame.Horizon1: return Color.FromArgb(235, 120, 30);
                case ForzaGame.Horizon2: return Color.FromArgb(40, 160, 210);
                default: return Color.FromArgb(60, 140, 230);
            }
        }

        // primary: the window's main actions, filled in Forza red.
        public static void Apply(Form form, params Button[] primary)
        {
            List<Button> main = new List<Button>(primary);
            DarkMenus();
            form.SuspendLayout();
            Walk(form, main);
            form.ResumeLayout(true);
        }

        private static void Walk(Control parent, List<Button> main)
        {
            foreach (Control child in new List<Control>(Children(parent)))
            {
                if (child is PartPreviewControl || child is DataGridView || child is PropertyGrid || child is ToolStrip)
                {
                    continue;
                }
                TextBox box = child as TextBox;
                if (box != null && !box.Multiline)
                {
                    FrameBox(box);
                    continue;
                }
                ComboBox combo = child as ComboBox;
                if (combo != null)
                {
                    new ComboPainter(combo);
                    continue;
                }
                Button button = child as Button;
                if (button != null)
                {
                    Paint(button, main.Contains(button));
                    continue;
                }
                ListView list = child as ListView;
                if (list != null)
                {
                    Rows(list);
                    continue;
                }
                if (child is Panel || child is TabPage)
                {
                    DarkScroll(child);
                }
                Walk(child, main);
            }
        }

        private static IEnumerable<Control> Children(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                yield return child;
            }
        }

        #region Boxes

        // A single-line box has no border of its own (its height is the font's): the frame is drawn by the panel around it, the box sits
        // centred in it, 24 high as the buttons beside it. The box keeps its place, width and anchors.
        private static void FrameBox(TextBox box)
        {
            Control parent = box.Parent;
            if (parent == null)
            {
                return;
            }
            box.BackColor = Field;
            box.Location = new Point(box.Left + 5, box.Top + 4);
            box.Width = Math.Max(20, box.Width - 10);
            PaintEventHandler paint = delegate(object sender, PaintEventArgs e)
            {
                if (!box.Visible || box.Parent != parent)
                {
                    return;
                }
                Rectangle frame = Around(box);
                using (Brush back = new SolidBrush(box.Enabled ? Field : DisabledBack))
                using (Pen pen = new Pen(box.Focused ? ForzaTheme.Red : Frame))
                {
                    e.Graphics.FillRectangle(back, frame);
                    e.Graphics.DrawRectangle(pen, frame);
                }
            };
            parent.Paint += paint;
            EventHandler redraw = delegate { parent.Invalidate(Rectangle.Inflate(Around(box), 40, 3)); };
            box.GotFocus += redraw;
            box.LostFocus += redraw;
            box.Move += delegate { parent.Invalidate(); };
            box.Resize += delegate { parent.Invalidate(); };
            box.VisibleChanged += redraw;
            box.EnabledChanged += delegate
            {
                box.BackColor = box.Enabled ? Field : DisabledBack;
                redraw(null, EventArgs.Empty);
            };
        }

        private static Rectangle Around(Control box)
        {
            return new Rectangle(box.Left - 5, box.Top - 4, box.Width + 9, 23);
        }

        #endregion

        #region Lists (combo boxes)

        // WinForms draws a flat combo box's border and arrow in the system's light colours: drawn over after each paint.
        private sealed class ComboPainter : NativeWindow
        {
            private readonly ComboBox combo;
            private bool hover;

            public ComboPainter(ComboBox combo)
            {
                this.combo = combo;
                combo.BackColor = Field;
                combo.HandleCreated += delegate { this.AssignHandle(combo.Handle); };
                combo.MouseEnter += delegate { this.hover = true; combo.Invalidate(); };
                combo.MouseLeave += delegate { this.hover = false; combo.Invalidate(); };
                combo.EnabledChanged += delegate { combo.Invalidate(); };
                if (combo.IsHandleCreated)
                {
                    this.AssignHandle(combo.Handle);
                }
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (m.Msg == 0x000F || m.Msg == 0x0318)      // WM_PAINT, WM_PRINTCLIENT
                {
                    using (Graphics g = (m.Msg == 0x0318) ? Graphics.FromHdc(m.WParam) : Graphics.FromHwnd(this.Handle))
                    {
                        this.Draw(g);
                    }
                }
            }

            private void Draw(Graphics g)
            {
                int w = this.combo.Width, h = this.combo.Height;
                Rectangle arrow = new Rectangle(w - 19, 1, 18, h - 2);
                bool on = this.combo.Enabled;
                if (this.combo.DropDownStyle == ComboBoxStyle.DropDownList && (!on || this.combo.DrawMode == DrawMode.Normal))
                {
                    // the system leaves a light frame around the text of a list that is off
                    using (Brush field = new SolidBrush(on ? Field : DisabledBack))
                    {
                        g.FillRectangle(field, 1, 1, w - 20, h - 2);
                    }
                    TextRenderer.DrawText(g, this.combo.Text, this.combo.Font, new Rectangle(3, 1, w - 24, h - 2), on ? ForzaTheme.Text : Disabled,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                using (Brush back = new SolidBrush(!on ? DisabledBack : this.hover ? ForzaTheme.RedDark : ForzaTheme.Raised))
                {
                    g.FillRectangle(back, arrow);
                }
                using (Pen inner = new Pen(on ? Field : DisabledBack))
                using (Pen pen = new Pen(this.combo.Focused || this.combo.DroppedDown ? ForzaTheme.Red : Frame))
                {
                    g.DrawRectangle(inner, 1, 1, w - 21, h - 3);
                    g.DrawRectangle(pen, 0, 0, w - 1, h - 1);
                    g.DrawLine(pen, w - 20, 1, w - 20, h - 2);
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int x = w - 10, y = (h / 2) - 1;
                using (Pen mark = new Pen(on ? ForzaTheme.Text : Disabled, 1.6f))
                {
                    g.DrawLines(mark, new Point[] { new Point(x - 4, y - 1), new Point(x, y + 3), new Point(x + 4, y - 1) });
                }
            }
        }

        #endregion

        #region Buttons

        private static void Paint(Button button, bool primary)
        {
            bool over = false, down = false;
            button.MouseEnter += delegate { over = true; button.Invalidate(); };
            button.MouseLeave += delegate { over = false; down = false; button.Invalidate(); };
            button.MouseDown += delegate { down = true; button.Invalidate(); };
            button.MouseUp += delegate { down = false; button.Invalidate(); };
            button.EnabledChanged += delegate { button.Invalidate(); };
            button.Paint += delegate(object sender, PaintEventArgs e)
            {
                bool on = button.Enabled;
                Color back = !on ? DisabledBack : down ? ForzaTheme.Red : primary ? (over ? Color.FromArgb(244, 62, 52) : ForzaTheme.Red) : over ? ForzaTheme.RedDark : ForzaTheme.Raised;
                Color edge = !on ? Color.FromArgb(48, 48, 52) : primary || over || button.Focused ? ForzaTheme.Red : Frame;
                Rectangle area = new Rectangle(0, 0, button.Width - 1, button.Height - 1);
                using (Brush around = new SolidBrush(ForzaTheme.Background))
                using (Brush fill = new SolidBrush(back))
                using (Pen pen = new Pen(edge))
                using (GraphicsPath shape = Rounded(area, 3))
                {
                    e.Graphics.FillRectangle(around, button.ClientRectangle);
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.FillPath(fill, shape);
                    e.Graphics.DrawPath(pen, shape);
                    e.Graphics.SmoothingMode = SmoothingMode.Default;
                }
                TextRenderer.DrawText(e.Graphics, button.Text, primary ? ForzaTheme.Bold : button.Font, button.ClientRectangle, on ? (primary ? Color.White : ForzaTheme.Text) : Disabled,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
        }

        public static GraphicsPath Rounded(Rectangle area, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(area.Left, area.Top, d, d, 180, 90);
            path.AddArc(area.Right - d, area.Top, d, d, 270, 90);
            path.AddArc(area.Right - d, area.Bottom - d, d, d, 0, 90);
            path.AddArc(area.Left, area.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        #endregion

        #region Rows and scroll bars

        // Rows 22 high (a details list takes its row height from its small images).
        private static void Rows(ListView list)
        {
            if (list.SmallImageList == null)
            {
                ImageList height = new ImageList();
                height.ImageSize = new Size(1, 22);
                list.SmallImageList = height;
                list.Disposed += delegate { height.Dispose(); };
            }
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window, string subApp, string idList);

        [DllImport("uxtheme.dll", EntryPoint = "#135")]
        private static extern int SetPreferredAppMode(int mode);

        [DllImport("uxtheme.dll", EntryPoint = "#136")]
        private static extern void FlushMenuThemes();

        // Without the process's dark mode Windows keeps some scroll bars light whatever the control's theme (Windows 10 1903 and later).
        private static void DarkMenus()
        {
            try
            {
                if (Environment.OSVersion.Version.Major != 10 || Environment.OSVersion.Version.Build >= 18362)
                {
                    SetPreferredAppMode(2);     // ForceDark
                    FlushMenuThemes();
                }
            }
            catch (Exception)
            {
                // an older Windows: the light parts stay
            }
        }

        private static void DarkScroll(Control control)
        {
            EventHandler set = delegate
            {
                try
                {
                    SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
                }
                catch (Exception)
                {
                }
            };
            control.HandleCreated += set;
            if (control.IsHandleCreated)
            {
                set(null, EventArgs.Empty);
            }
        }

        #endregion
    }
}
