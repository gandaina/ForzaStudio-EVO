namespace ForzaStudio
{
    using System;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    // The banner: the target game's name in big letters with what the window does under it, the game's colour coming in from the right on
    // slanted bands as in the games' menus. The same height in every port window.
    internal sealed class GameBanner : Panel
    {
        private readonly string game;
        private readonly string sub;
        private readonly Color accent;

        public GameBanner(string game, string sub, Color accent)
        {
            this.game = game;
            this.sub = sub;
            this.accent = accent;
            this.Height = 72;
            this.DoubleBuffered = true;
            this.ResizeRedraw = true;
            this.BackColor = ForzaTheme.Background;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int w = Math.Max(1, this.Width), h = this.Height;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int start = Math.Max(420, w / 3);
            if (w > start)
            {
                Rectangle right = new Rectangle(start, 0, w - start, h);
                using (Brush glow = new LinearGradientBrush(new Rectangle(right.X - 1, 0, right.Width + 2, h), Color.FromArgb(0, this.accent), Color.FromArgb(95, this.accent), 0f))
                {
                    g.FillRectangle(glow, right);
                }
                int[] bands = { 300, 210, 150, 110 }, widths = { 62, 34, 18, 8 }, alphas = { 26, 44, 78, 150 };
                for (int i = 0; i < bands.Length; i++)
                {
                    using (GraphicsPath band = ForzaTheme.Slanted(new Rectangle(w - bands[i], 0, widths[i] + 24, h), 24))
                    using (Brush brush = new SolidBrush(Color.FromArgb(alphas[i], this.accent)))
                    {
                        g.FillPath(brush, band);
                    }
                }
            }
            using (GraphicsPath mark = ForzaTheme.Slanted(new Rectangle(10, 14, 16, 42), 9))
            using (Brush bar = new SolidBrush(this.accent))
            {
                g.FillPath(bar, mark);
            }
            TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            using (Font big = new Font("Segoe UI", 22f, FontStyle.Bold | FontStyle.Italic))
            {
                Size forza = TextRenderer.MeasureText(g, "FORZA ", big, new Size(int.MaxValue, int.MaxValue), flags);
                TextRenderer.DrawText(g, "FORZA", big, new Point(34, 6), ForzaTheme.Red, flags);
                TextRenderer.DrawText(g, this.game.Substring(6), big, new Point(34 + forza.Width, 6), ForzaTheme.Text, flags);
            }
            TextRenderer.DrawText(g, this.sub, ForzaTheme.Bold, new Point(36, 46), ForzaTheme.TextDim, flags);
            g.SmoothingMode = SmoothingMode.Default;
            using (Brush line = new LinearGradientBrush(new Rectangle(0, 0, w, h), ForzaTheme.Red, this.accent, 0f))
            {
                g.FillRectangle(line, 0, h - 2, w, 2);
            }
        }
    }
}
