namespace ForzaStudio
{
    using System;
    using System.Drawing;
    using System.Runtime.CompilerServices;
    using System.Windows.Forms;

    // Every window fits the screen it opens on (user 2026-12-08: a user on 1366 x 768 could not see some commands;
    // "schermo minimo 720p da gestire" = 1280 x 720, about 1280 x 680 without the taskbar).
    // A window larger than the free area opens as large as the area, inside it; its minimum size is cut to the area too.
    // When that leaves the window smaller than it needs (its MinimumSize, else the size it was built at), it gets
    // scroll bars over its full layout: every command stays reachable, nothing is scaled down. On a screen where the
    // window fits nothing changes.
    // Applied once per window: on Load for the windows that ForzaTheme.Apply styles, and from Application.Idle for any
    // other open window (Install, at start-up).
    public static class ScreenFit
    {
        private static readonly ConditionalWeakTable<Form, object> Done = new ConditionalWeakTable<Form, object>();
        private static readonly ConditionalWeakTable<Control, object> Hooked = new ConditionalWeakTable<Control, object>();

        // Tests: the work area to fit into instead of the real screen's (an off-screen rectangle keeps windows hidden).
        public static Rectangle? TestArea;

        public static void Install()
        {
            Application.Idle += delegate
            {
                foreach (Form form in Application.OpenForms)
                {
                    object seen;
                    if (!Done.TryGetValue(form, out seen) && form.IsHandleCreated)
                    {
                        Fit(form);
                    }
                }
            };
        }

        // The size fits at once (ForzaTheme.Apply runs at the end of a constructor, before the window's own Load
        // handlers lay out split panes on its size), then again on Load (before the window is first painted).
        public static void Hook(Form form)
        {
            object seen;
            if (Hooked.TryGetValue(form, out seen))
            {
                return;
            }
            Hooked.Add(form, null);
            if (form.IsHandleCreated && form.Visible)
            {
                Fit(form);
                return;
            }
            if (form.TopLevel && !form.IsMdiChild && form.WindowState == FormWindowState.Normal)
            {
                FitWindow(form);
            }
            form.Load += delegate { Fit(form); };
        }

        public static Rectangle WorkArea(Form form)
        {
            if (TestArea.HasValue)
            {
                return TestArea.Value;
            }
            Form owner = form.Owner;
            Screen screen = (owner != null && owner.IsHandleCreated) ? Screen.FromControl(owner)
                : (form.IsHandleCreated ? Screen.FromControl(form) : Screen.FromPoint(Cursor.Position));
            return screen.WorkingArea;
        }

        public static void Fit(Form form)
        {
            object seen;
            if (Done.TryGetValue(form, out seen))
            {
                return;
            }
            Done.Add(form, null);
            if (form.IsMdiChild || form.TopLevel == false || form.WindowState == FormWindowState.Minimized)
            {
                return;
            }
            FitWindow(form);
            // a panel whose commands go past its edges scrolls (narrow split panes, small windows), now and after a resize
            ScrollOverflow(form);
            form.ResizeEnd += delegate { ScrollOverflow(form); };
            FormWindowState last = form.WindowState;
            form.SizeChanged += delegate
            {
                if (form.WindowState != last)
                {
                    last = form.WindowState;
                    ScrollOverflow(form);
                }
            };
        }

        // Panels, split panes and tab pages whose visible children reach past their client area get scroll bars
        // (never taken away again: a panel that fits shows none). The window itself is FitWindow's.
        public static void ScrollOverflow(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (!child.Visible)
                {
                    continue;
                }
                TabControl tabs = child as TabControl;
                if (tabs != null)
                {
                    object hooked;
                    if (!Hooked.TryGetValue(tabs, out hooked))
                    {
                        // a page that is not shown has no visible children: it is checked when it is picked
                        Hooked.Add(tabs, null);
                        tabs.SelectedIndexChanged += delegate { if (tabs.SelectedTab != null) { ScrollOverflowPage(tabs.SelectedTab); } };
                    }
                }
                ScrollableControl pane = child as ScrollableControl;
                if (pane != null && !pane.AutoScroll && (pane is Panel || pane is TabPage) && !(pane is UserControl) && Overflows(pane))
                {
                    pane.AutoScroll = true;
                }
                if (child.Controls.Count > 0 && !(child is UserControl) && !(child is DataGridView) && !(child is PropertyGrid) && !(child is NumericUpDown))
                {
                    ScrollOverflow(child);
                }
            }
        }

        // A pane docked under a list (the port windows' "Selected car" under the car list) at its full height while there
        // is room; on a low window at most 45% of the area, scrolling, so the list keeps the rest.
        public static void ShareWithList(Panel pane, Control area, int full)
        {
            EventHandler fit = delegate
            {
                int height = Math.Min(full, Math.Max(96, area.Height * 45 / 100));
                if (pane.Height != height)
                {
                    pane.Height = height;
                }
                pane.AutoScroll = height < full;
                ScrollOverflow(pane);    // a Fill panel inside it scrolls instead
            };
            area.Resize += fit;
            fit(null, EventArgs.Empty);
        }

        private static void ScrollOverflowPage(TabPage page)
        {
            if (!page.AutoScroll && Overflows(page))
            {
                page.AutoScroll = true;
            }
            ScrollOverflow(page);
        }

        private static bool Overflows(Control pane)
        {
            Rectangle client = pane.ClientRectangle;
            if (client.Width <= 0 || client.Height <= 0)
            {
                return false;
            }
            foreach (Control c in pane.Controls)
            {
                if (c is TabControl && c.Left < 0)
                {
                    continue;       // a tab host: its white border is outside on purpose (the strip and the page scrolled away, user 2027-01-01)
                }
                if (c.Visible && c.Dock == DockStyle.None && (c.Right > client.Width + 2 || c.Bottom > client.Height + 2))
                {
                    return true;
                }
            }
            return false;
        }

        private static void FitWindow(Form form)
        {
            Rectangle area = WorkArea(form);
            Size minimum = form.MinimumSize;
            bool tooBig = form.Width > area.Width || form.Height > area.Height;
            bool minimumTooBig = minimum.Width > area.Width || minimum.Height > area.Height;
            if (!tooBig && !minimumTooBig)
            {
                if (form.WindowState == FormWindowState.Normal && !TestArea.HasValue)
                {
                    KeepInside(form, area);
                }
                return;
            }
            // what the layout needs, as client size: the declared minimum, else the size the window was built at
            Size frame = form.Size - form.ClientSize;
            Size needed = new Size(
                (minimum.Width > 0) ? Math.Max(0, minimum.Width - frame.Width) : form.ClientSize.Width,
                (minimum.Height > 0) ? Math.Max(0, minimum.Height - frame.Height) : form.ClientSize.Height);
            form.MinimumSize = new Size(Math.Min(minimum.Width, area.Width), Math.Min(minimum.Height, area.Height));
            if (form.MaximumSize.Width > 0 || form.MaximumSize.Height > 0)
            {
                form.MaximumSize = new Size(
                    (form.MaximumSize.Width > 0) ? Math.Max(form.MinimumSize.Width, form.MaximumSize.Width) : 0,
                    (form.MaximumSize.Height > 0) ? Math.Max(form.MinimumSize.Height, form.MaximumSize.Height) : 0);
            }
            if (form.WindowState == FormWindowState.Normal)
            {
                form.Size = new Size(Math.Min(form.Width, area.Width), Math.Min(form.Height, area.Height));
            }
            Size client = form.ClientSize;
            if (needed.Width > client.Width || needed.Height > client.Height)
            {
                form.AutoScroll = true;
                form.AutoScrollMinSize = new Size(
                    (needed.Width > client.Width) ? needed.Width : 0,
                    (needed.Height > client.Height) ? needed.Height : 0);
            }
            if (form.WindowState == FormWindowState.Normal)
            {
                KeepInside(form, area);
            }
        }

        // The window inside the work area (centred where it was centred, else moved in by the least).
        private static void KeepInside(Form form, Rectangle area)
        {
            Rectangle bounds = form.Bounds;
            int x = bounds.X, y = bounds.Y;
            if (form.StartPosition == FormStartPosition.CenterScreen || bounds.Width >= area.Width || bounds.Height >= area.Height)
            {
                if (bounds.Width >= area.Width || x < area.Left || x + bounds.Width > area.Right)
                {
                    x = area.Left + Math.Max(0, (area.Width - bounds.Width) / 2);
                }
                if (bounds.Height >= area.Height || y < area.Top || y + bounds.Height > area.Bottom)
                {
                    y = area.Top + Math.Max(0, (area.Height - bounds.Height) / 2);
                }
            }
            x = Math.Max(area.Left, Math.Min(x, area.Right - bounds.Width));
            y = Math.Max(area.Top, Math.Min(y, area.Bottom - bounds.Height));
            if (x != bounds.X || y != bounds.Y)
            {
                form.Location = new Point(x, y);
            }
        }
    }
}
