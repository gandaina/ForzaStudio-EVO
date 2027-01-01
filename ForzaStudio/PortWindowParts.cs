// Parts the FM3 and FM2 port windows share with the FM4 window (CarPortForm), so the three look and work alike
// (user 2026-11-28: for 0.0.8 the FM2 and FM3 windows must match FM4's in size and functions; docs/PORT_PARITY.md).
namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    internal static class PortWindowParts
    {
        // The car's zip has a digital dash of its own (FM3 keeps its dashes elsewhere: the port finds and keeps them).
        public static bool HasDash(string root, string media)
        {
            try
            {
                string zip = GamePaths.FindMedia(root, "cars", media);
                return zip != null && File.Exists(zip) && new ForzaZip(zip).Entries.Exists(delegate(ForzaZip.Entry e) { return e.Name.EndsWith(".fbf", StringComparison.OrdinalIgnoreCase); });
            }
            catch (Exception)
            {
                return false;       // the port looks again, and keeps a dash it finds
            }
        }

        // The window's size, as the FM4 window's: most of the screen (at 1360 x 900 the car list's columns and the pack's
        // scrolled sideways, user 2026-11-13), never below the minimum, never above the screen's working area.
        public static void SizeToScreen(Form form)
        {
            form.MinimumSize = new Size(1100, 680);   // 680: a 720p screen without the taskbar (2026-12-08)
            Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
            form.Size = new Size(Math.Max(1100, Math.Min(1900, work.Width - 40)), Math.Max(680, Math.Min(1080, work.Height - 40)));
            form.StartPosition = FormStartPosition.CenterScreen;
        }

        // The window's title: "Import Car From Another Forza: FH1 > FM3" / "Create DLC Package: FH1 > FM3" once the source
        // game is known (sourceTag null before the cars load).
        public static string Title(PortMode mode, string sourceTag, ForzaGame target)
        {
            string what = (mode == PortMode.Dlc) ? "Create DLC Package" : "Import Car From Another Forza";
            return what + ": " + (string.IsNullOrEmpty(sourceTag) ? "" : sourceTag + " > ") + GameInfo.Tag(target);
        }

        private sealed class SourceGame
        {
            public string Folder;
            public string Caption;      // "Forza Motorsport 4"

            public override string ToString()
            {
                return this.Folder;     // what the box's text becomes when it is picked
            }
        }

        // The source row, as the FM4 window's: "Source game:", a list of the games set in Tools > Settings (any game folder
        // can be typed or browsed too), Folder... and Package.... The target game is left out of the list.
        // changed: the text changed (the info line follows); packages: the Package... button (the window's own way).
        public static ComboBox SourceRow(Form owner, Panel parent, int y, string value, ForzaGame target, EventHandler changed, EventHandler packages, string packagesTip)
        {
            Label label = new Label();
            label.Text = "Source game:";
            label.Location = new Point(10, y + 4);
            label.AutoSize = true;
            ComboBox box = new ComboBox();
            box.DropDownStyle = ComboBoxStyle.DropDown;
            box.DrawMode = DrawMode.OwnerDrawFixed;
            box.Location = new Point(215, y);
            box.Width = parent.Width - 215 - 282;
            box.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            box.Text = value;
            box.DropDown += delegate { FillSourceGames(box, target); };
            box.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                e.DrawBackground();
                if (e.Index < 0)
                {
                    return;
                }
                SourceGame game = box.Items[e.Index] as SourceGame;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                Rectangle area = e.Bounds;
                if (game == null)
                {
                    TextRenderer.DrawText(e.Graphics, box.Items[e.Index].ToString(), box.Font, area, ForzaTheme.TextDim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    return;
                }
                TextRenderer.DrawText(e.Graphics, game.Caption, ForzaTheme.Bold, new Rectangle(area.X + 2, area.Y, 190, area.Height), selected ? Color.White : ForzaTheme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(e.Graphics, game.Folder, box.Font, new Rectangle(area.X + 196, area.Y, area.Width - 198, area.Height), selected ? Color.White : ForzaTheme.TextDim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis);
            };
            if (changed != null)
            {
                box.TextChanged += changed;
            }
            FillSourceGames(box, target);

            Button browse = new Button();
            browse.Text = "Folder...";
            browse.Size = new Size(72, 24);
            browse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            browse.Location = new Point(parent.Width - 276, y - 2);
            new ToolTip().SetToolTip(browse, "Another game folder (with default.xex and Media)");
            browse.Click += delegate
            {
                using (FolderBrowserDialog dialog = new FolderBrowserDialog())
                {
                    dialog.Description = "The source game folder (with default.xex and Media)";
                    dialog.ShowNewFolderButton = false;
                    if (Directory.Exists(box.Text))
                    {
                        dialog.SelectedPath = box.Text;
                    }
                    if (dialog.ShowDialog(owner) == DialogResult.OK)
                    {
                        box.Text = dialog.SelectedPath;
                    }
                }
            };
            Button file = new Button();
            file.Text = "Package...";
            file.Size = new Size(72, 24);
            file.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            file.Location = new Point(parent.Width - 200, y - 2);
            new ToolTip().SetToolTip(file, packagesTip);
            file.Click += packages;
            parent.Controls.Add(label);
            parent.Controls.Add(box);
            parent.Controls.Add(browse);
            parent.Controls.Add(file);
            return box;
        }

        // The list of the source box: FM4 and the source games of Tools > Settings > Folders, without the target game
        // (read again each time the list opens).
        public static void FillSourceGames(ComboBox box, ForzaGame target)
        {
            string text = box.Text;
            box.Items.Clear();
            string fm4 = GameInfo.ConfiguredFolder(ForzaGame.Motorsport4);
            if (target != ForzaGame.Motorsport4 && !string.IsNullOrEmpty(fm4))
            {
                box.Items.Add(new SourceGame { Folder = fm4, Caption = GameInfo.Name(ForzaGame.Motorsport4) });
            }
            foreach (string[] source in SettingsForm.SourceFolders)
            {
                string folder = AppSettings.Get(source[0], "");
                string caption = source[1].TrimEnd(':');
                if (folder.Length > 0 && !string.Equals(caption, GameInfo.Name(target), StringComparison.OrdinalIgnoreCase))
                {
                    box.Items.Add(new SourceGame { Folder = folder, Caption = caption });
                }
            }
            if (box.Items.Count == 0)
            {
                box.Items.Add("No source games yet: set them in Tools > Settings > Folders");
            }
            box.Text = text;
        }

        // The line under the source, as the FM4 window's: the game, its DLC in Xenia (headers only, DlcCatalog), and what
        // is missing and where it is set. problem: something is missing (drawn yellow). packFiles: the package files added
        // with Package... (listed with the game's cars).
        public static string DescribeSource(string source, bool withDlc, ForzaGame target, int packFiles, out bool problem)
        {
            problem = true;
            string extra = (packFiles > 0) ? string.Format(CultureInfo.InvariantCulture, "  + {0} package file(s) (Package...).", packFiles) : "";
            if (source.Length == 0)
            {
                return "Choose the source game in the list (the games set in Tools > Settings > Folders), or Folder... / Package...";
            }
            if (!Directory.Exists(source))
            {
                return "Folder not found.";
            }
            ForzaGame game;
            try
            {
                game = GameInfo.Detect(source);
            }
            catch (Exception)
            {
                game = ForzaGame.Unknown;
            }
            if (game == ForzaGame.Unknown)
            {
                return "Not a game folder (no default.xex / Media of a Forza this window reads).";
            }
            if (game == target)
            {
                return GameInfo.Name(game) + ": the same game as the target, not a source.";
            }
            string text = GameInfo.Name(game) + " (game).";
            if (!withDlc)
            {
                problem = false;
                return text + "  DLC: not included (box below)." + extra;
            }
            if (AppSettings.Get(SettingsForm.XeniaKey, "").Length == 0)
            {
                return text + "  DLC: the Xenia folder is not set (Tools > Settings > Folders > Xenia)." + extra;
            }
            string content = InstalledDlc.ContentFolder(game);
            if (content == null)
            {
                problem = false;
                return text + "  DLC: none installed in Xenia for this game." + extra;
            }
            int packs = 0;
            int known = 0;
            int cars = 0;
            uint title = InstalledDlc.TitleId(game);
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(content))
            {
                DlcCatalog.Header header = DlcCatalog.ReadHeader(file);
                if (header == null || header.TitleId != title || seen.ContainsKey(header.ContentId))
                {
                    continue;
                }
                seen[header.ContentId] = true;
                packs++;
                DlcCatalog.Pack pack = DlcCatalog.Find(header);
                if (pack != null)
                {
                    known++;
                    cars += pack.Cars.Count;
                }
            }
            problem = false;
            string dlc = string.Format(CultureInfo.InvariantCulture, "  DLC in Xenia: {0} packages", packs);
            if (known > 0)
            {
                dlc += string.Format(CultureInfo.InvariantCulture, " ({0} cars in the {1} known ones{2})", cars, known, (known < packs) ? string.Format(CultureInfo.InvariantCulture, ", {0} read when loading", packs - known) : "");
            }
            return text + dlc + "." + extra;
        }

        // The info label under the source box, placed as the FM4 window's.
        public static Label SourceInfo(Panel parent)
        {
            Label info = new Label();
            info.Location = new Point(215, 36);
            info.Size = new Size(parent.Width - 215 - 130, 18);
            info.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            info.AutoEllipsis = true;
            info.ForeColor = ForzaTheme.TextDim;
            parent.Controls.Add(info);
            return info;
        }

        // The colours of the car list at the right of the "Cars" header, as the FM4 window draws them (user 2026-11-08).
        public static void Legend(Control header, string[] names, Color[] colors)
        {
            header.Paint += delegate(object sender, PaintEventArgs e)
            {
                int x = header.Width - 8;
                for (int i = names.Length - 1; i >= 0; i--)
                {
                    Size size = TextRenderer.MeasureText(names[i], ForzaTheme.Regular);
                    x -= size.Width;
                    TextRenderer.DrawText(e.Graphics, names[i], ForzaTheme.Regular, new Point(x, 7), colors[i]);
                    x -= 14;
                    using (Brush dot = new SolidBrush(colors[i]))
                    {
                        e.Graphics.FillEllipse(dot, x, 11, 9, 9);
                    }
                    x -= 14;
                }
            };
            header.Resize += delegate { header.Invalidate(); };
        }

        // The class badge colours of the car list (letter -> colour): the source game's CarClasses, then the target's for
        // the letters it lacks. Empty when neither database has the table (FM2).
        public static Dictionary<string, Color> ClassColors(string source, string target)
        {
            Dictionary<string, Color> colors = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in new string[] { source, target })
            {
                try
                {
                    string db = (root == null) ? null : Path.Combine(Path.Combine(Path.Combine(root, "Media"), "db"), "gamedb.slt");
                    if (db == null || !File.Exists(db))
                    {
                        continue;
                    }
                    using (GameDatabase game = new GameDatabase(File.ReadAllBytes(db)))
                    {
                        foreach (KeyValuePair<string, Color> one in game.ClassColors())
                        {
                            if (!colors.ContainsKey(one.Key))
                            {
                                colors[one.Key] = one.Value;
                            }
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                }
                catch (IOException)
                {
                }
            }
            return colors;
        }

        // Click a header to sort by it, again to reverse, as the FM4 window's list. items: the window's rows, which 'show' puts in the list
        // (its Filter). The arrow is drawn by CarPortFm3Form.StyleList from the header's Tag.
        public static void Sortable(ListView list, List<ListViewItem> items, Action show)
        {
            list.ColumnClick += delegate(object sender, ColumnClickEventArgs e)
            {
                int column = e.Column, sign = ((list.Columns[column].Tag as string) == "▲") ? -1 : 1;
                foreach (ColumnHeader header in list.Columns)
                {
                    header.Tag = (header.Index == column) ? ((sign > 0) ? "▲" : "▼") : null;
                }
                List<ListViewItem> before = new List<ListViewItem>(items);
                Dictionary<ListViewItem, int> place = new Dictionary<ListViewItem, int>();
                for (int i = 0; i < before.Count; i++)
                {
                    place[before[i]] = i;
                }
                items.Sort(delegate(ListViewItem x, ListViewItem y)
                {
                    string a = (column < x.SubItems.Count) ? x.SubItems[column].Text : "", b = (column < y.SubItems.Count) ? y.SubItems[column].Text : "";
                    double p, q;
                    // numbers, then texts, then the rows without a value
                    int ka = double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out p) ? 0 : (a.Length > 0) ? 1 : 2;
                    int kb = double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out q) ? 0 : (b.Length > 0) ? 1 : 2;
                    int result = (ka != kb) ? sign * ka.CompareTo(kb) : (ka == 0) ? p.CompareTo(q) : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                    return (result != 0) ? sign * result : place[x].CompareTo(place[y]);
                });
                ListViewItem selected = (list.SelectedItems.Count == 1) ? list.SelectedItems[0] : null;
                show();
                if (selected != null && selected.ListView == list)
                {
                    selected.Selected = true;
                    selected.EnsureVisible();
                }
                list.Invalidate();
            };
        }

        // A target car whose colour list (Combo_Colors) a ported car can take.
        public sealed class ColourCar
        {
            public string MediaName;
            public string Name;
            public long Year;
            public long Count;
        }

        // "the source's", then the target's cars: the same make first, the nearest year first.
        public static void FillColours(ComboBox box, List<ColourCar> cars, string media, int year)
        {
            box.Items.Clear();
            box.Items.Add(new CarPort.Choice { Value = null, Label = "the source's" });
            if (media != null)
            {
                string code = media.Split('_')[0] + "_";
                List<ColourCar> sorted = new List<ColourCar>(cars);
                sorted.Sort(delegate(ColourCar a, ColourCar b)
                {
                    long x = a.MediaName.StartsWith(code, StringComparison.OrdinalIgnoreCase) ? Math.Abs(a.Year - year) : 100000;
                    long y = b.MediaName.StartsWith(code, StringComparison.OrdinalIgnoreCase) ? Math.Abs(b.Year - year) : 100000;
                    return (x != y) ? x.CompareTo(y) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
                foreach (ColourCar car in sorted)
                {
                    box.Items.Add(new CarPort.Choice { Value = car.MediaName, Label = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}  ({1}, {2} colour{3})", car.Name, car.MediaName, car.Count, car.Count == 1 ? "" : "s") });
                }
            }
            box.SelectedIndex = 0;
        }

        // The Package... files the kept pack's cars come from: opened again with the pack, or those cars would be left out of it.
        public static void KeepPackFiles(string key, List<string> files, bool needed)
        {
            AppSettings.Set(key + ".PackFiles", needed ? string.Join("|", files.ToArray()) : "");
        }

        public static void RestorePackFiles(string key, string source, List<string> files)
        {
            if (!string.Equals(AppSettings.Get(key + ".PackSource", ""), source, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            foreach (string file in AppSettings.Get(key + ".PackFiles", "").Split('|'))
            {
                if (file.Length > 0 && System.IO.File.Exists(file) && !files.Contains(file))
                {
                    files.Add(file);
                }
            }
        }

        // The search row in the room there is: a narrow window gets a shorter search box instead of a scroll bar over the row.
        public static void FitFilter(Control row, Control search, Control inTarget, Control withDlc)
        {
            int free = row.ClientSize.Width - 62 - 16 - inTarget.Width - 16 - withDlc.Width - 8;
            search.Width = Math.Max(90, Math.Min(260, free));
            inTarget.Left = search.Left + search.Width + 16;
            withDlc.Left = (free >= 260) ? Math.Max(620, inTarget.Right + 16) : inTarget.Right + 16;
        }

        // A pack panel lower than this (720p screens) gets its rows closer: one line of hint, New Pack on the Xenia rows.
        public const int LowPackPanel = 360;

        // The Xenia line of a pack panel, as the FM4 window's: the folder of Tools > Settings (set only there) and whether it
        // is there. Returns the text; problem: not set or not found (drawn yellow).
        public static string XeniaInfo(out bool problem)
        {
            string xenia = AppSettings.Get(SettingsForm.XeniaKey, "").Trim();
            problem = true;
            if (xenia.Length == 0)
            {
                return "not set: Settings... > Folders > Xenia";
            }
            if (!Directory.Exists(xenia))
            {
                return xenia + "  (folder not found)";
            }
            problem = false;
            return xenia;
        }

        // Tools > Settings on its Folders tab; true when the user pressed OK.
        public static bool OpenFolderSettings(Form owner)
        {
            using (SettingsForm settings = new SettingsForm("Folders"))
            {
                return settings.ShowDialog(owner) == DialogResult.OK;
            }
        }
    }
}
