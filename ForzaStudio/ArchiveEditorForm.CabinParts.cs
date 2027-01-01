namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Windows.Forms;

    // Seats / Steering Wheel... of the PART tab (user 2026-12-26): parts of their own by weight reduction (CabinParts, CabinRows).
    // One undo step; Save writes the models, the texture and the rows.
    public partial class ArchiveEditorForm
    {
        private void ShowCabinParts()
        {
            const string Title = "Seats / Steering Wheel";
            if (this.zip == null || this.currentEntry == null || !this.currentEntry.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Open a car's model first.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string done, select = null;
            List<string> made;
            ForzaZip.Entry cockpit;
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                this.CommitPartEdit(PartReload.Now);
                byte[] shown = this.zip.Read(this.currentEntry);
                string folder = this.ModelFolder;
                Dictionary<string, ForzaZip.Entry> models = this.CarModelFiles(this.zip, folder);
                if (!GameForm.Handles(shown) || !models.TryGetValue("_cockpit", out cockpit))
                {
                    MessageBox.Show(this, "Seats and steering wheels by weight reduction are for FM3, FM4, FH1 and FH2 cars with a cockpit model.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string cockpitName = cockpit.Name.Substring(folder.Length), car = cockpitName.Substring(0, cockpitName.Length - "_cockpit.carbin".Length);
                CarbinFamily family = GameForm.Family(shown);
                ModCar mod = ModCarOf(this.zip.FilePath);
                if (family != CarbinFamily.Motorsport4 && mod == null)
                {
                    MessageBox.Show(this, OnlyFromDatabase, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string root = (family == CarbinFamily.Motorsport4) ? GameInfo.ConfiguredFolder(ForzaGame.Motorsport4) : mod.Root;
                WeightDb rowsOf = this.OpenWeightDb(mod, root, car);
                if (rowsOf.Cannot != null)
                {
                    MessageBox.Show(this, "The pieces come with a weight reduction, and its rows cannot be written here: " + rowsOf.Cannot + ".", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                CabinParts.Target target = new CabinParts.Target();
                foreach (KeyValuePair<string, ForzaZip.Entry> model in models)
                {
                    target.Models[model.Key] = GameForm.ToMotorsport4(this.zip.Read(model.Value));
                }
                ForzaZip.Entry interior = this.zip.Find(folder + InteriorAtlas.AtlasFile), body = this.zip.Find(folder + "nodamage.xds");
                target.Interior = (interior == null) ? null : this.zip.Read(interior);
                target.Body = (body == null) ? null : this.zip.Read(body);
                target.Family = family;
                ForzaZip.Entry settings = this.zip.Find(folder + "shadersettings.xml");
                target.Settings = (settings == null) ? null : this.zip.Read(settings);
                target.HasFile = delegate(string name) { return this.zip.Find(folder + name) != null; };
                List<KeyValuePair<int, string>> now;
                using (SqliteDatabase db = SqliteDatabase.FromBytes(rowsOf.Database))
                {
                    now = HaltechRows.Called(db, rowsOf.Media);
                }
                ShaderTextures table = ShaderTextures.For(root ?? this.GameRoot);
                using (CabinPartsForm form = new CabinPartsForm(target, table, rowsOf.Media, now, delegate { return this.PickCabinSource(target); }, delegate(string path) { return this.LooseCabinSource(path, target); }))
                {
                    form.Icon = this.Icon;
                    if (form.ShowDialog(this) != DialogResult.OK || form.Result == null)
                    {
                        return;
                    }
                    Cursor.Current = Cursors.WaitCursor;
                    // the rows first: when they cannot be made no file of the zip has changed
                    List<string> report = new List<string>();
                    byte[] rows = this.BuildWeightRows(rowsOf, delegate(byte[] full, byte[] into, HashSet<long> taken)
                    {
                        return HaltechRows.Write(full, into, rowsOf.Media, taken, report, delegate(int level, List<string> names) { CabinRows.Change(level, names, form.Choices); }, CabinRows.IsOurs);
                    });
                    if (rows == null && form.Result.Models.Count == 0)
                    {
                        this.SetStatus("Seats / steering wheel: nothing to change.");
                        return;
                    }
                    Dictionary<ForzaZip.Entry, byte[]> written = new Dictionary<ForzaZip.Entry, byte[]>();
                    foreach (KeyValuePair<string, byte[]> model in form.Result.Models)
                    {
                        written[models[model.Key]] = GameForm.Back(this.zip.Read(models[model.Key]), target.Models[model.Key], model.Value);
                    }
                    foreach (KeyValuePair<ForzaZip.Entry, byte[]> model in written)
                    {
                        this.zip.Replace(model.Key, model.Value);
                    }
                    if (form.Result.Interior != null)
                    {
                        this.zip.Replace(interior, form.Result.Interior);
                    }
                    foreach (KeyValuePair<string, byte[]> file in form.Result.Files)
                    {
                        this.PutDashFile(folder + file.Key, file.Value);
                    }
                    if (rows != null)
                    {
                        this.PutDashFile(rowsOf.Name, rows);
                    }
                    made = form.NewParts;
                    select = (made.Count > 0) ? made[0] : null;
                    done = ((made.Count > 0) ? string.Join(", ", made.ToArray()) + ": new in the cockpit and in the main model" : "Seats / steering wheel")
                        + ((report.Count > 0) ? "; weight reduction " + string.Join(", ", report.ToArray()) : "")
                        + ". Move, turn and scale here; Save writes it all   (Ctrl+Z: undo)";
                }
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message + "\n\nNothing was changed.", Title, MessageBoxButtons.OK, MessageBoxIcon.Hand);
                return;
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
            this.editSection = null;
            this.ClearPreviewCache();
            this.PopulateTree();
            this.SelectEntry(cockpit.Name);
            this.ReloadModelKeepingView();
            TreeNode node = (select == null) ? null : FindPart(this.tvModel.Nodes, select);
            if (node != null)
            {
                // the first new piece of each kind in place of the others of that kind
                foreach (string slot in CabinParts.Slots)
                {
                    string shows = made.Find(delegate(string name) { return CabinParts.SlotOf(name) == slot; });
                    foreach (TreeNode other in node.Parent.Nodes)
                    {
                        if (shows != null && (other.Text.Equals(slot, StringComparison.OrdinalIgnoreCase) || slot.Equals(CabinParts.SlotOf(other.Text), StringComparison.OrdinalIgnoreCase)))
                        {
                            other.Checked = other.Text.Equals(shows, StringComparison.OrdinalIgnoreCase);
                        }
                    }
                }
                this.tvModel.SelectedNode = node;
                node.EnsureVisible();
            }
            this.UpdateTitle();
            this.SetStatus(done);
        }

        // A car of the editor's list (or a file it opens) as a source of seats; null when cancelled.
        private CabinParts.Source PickCabinSource(CabinParts.Target target)
        {
            ForzaZip from;
            string folder, label;
            if (!this.PickPartSource(out from, out folder, out label))
            {
                return null;
            }
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
                string inside = null;
                foreach (KeyValuePair<string, ForzaZip.Entry> file in this.CarModelFiles(from, folder))
                {
                    files[file.Key] = from.Read(file.Value);
                    inside = file.Value.Name.Substring(0, file.Value.Name.LastIndexOf('/') + 1);
                }
                if (files.Count == 0)
                {
                    throw new InvalidDataException("no car model in it.");
                }
                return CabinSource(label, files, target, delegate(string name)
                {
                    ForzaZip.Entry entry = from.Find(inside + name);
                    return (entry == null) ? null : from.Read(entry);
                });
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, label + ": " + exception.Message, "Seats / Steering Wheel", MessageBoxButtons.OK, MessageBoxIcon.Hand);
                return null;
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
        }

        // One .carbin on the disk, with the car's other files when they are next to it.
        private CabinParts.Source LooseCabinSource(string path, CabinParts.Target target)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path)), stem = Path.GetFileNameWithoutExtension(path);
            foreach (string end in new string[] { "_cockpit", "_lod0" })
            {
                stem = stem.EndsWith(end, StringComparison.OrdinalIgnoreCase) ? stem.Substring(0, stem.Length - end.Length) : stem;
            }
            Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
            foreach (string key in new string[] { "", "_cockpit" })
            {
                string file = Path.Combine(folder, stem + key + ".carbin");
                if (File.Exists(file))
                {
                    files[key] = File.ReadAllBytes(file);
                }
            }
            if (files.Count == 0)
            {
                files["_cockpit"] = File.ReadAllBytes(path);        // a _lod0 alone: close-up parts, as in a cockpit
            }
            else if (files.Count == 1 && files.ContainsKey("") && CarbinFormat.Identify(files[""]).Family == CarbinFamily.Motorsport4 && new CarbinModel(files[""]).DrawLists.Count == 2)
            {
                files["_cockpit"] = files[""];                      // a file of any name with LOD 0 only
                files.Remove("");
            }
            return CabinSource(Path.GetFileName(path), files, target, delegate(string name)
            {
                string file = Path.Combine(folder, name);
                return File.Exists(file) ? File.ReadAllBytes(file) : null;
            });
        }

        private static CabinParts.Source CabinSource(string label, Dictionary<string, byte[]> files, CabinParts.Target target, Func<string, byte[]> read)
        {
            CarbinFamily family = CarbinFamily.Unknown;
            foreach (byte[] file in new List<byte[]>(files.Values))
            {
                family = GameForm.Family(file);
                if (family == target.Family && GameForm.Handles(file))
                {
                    // a car of the same game: its own names stay
                    Dictionary<string, byte[]> same = new Dictionary<string, byte[]>();
                    foreach (KeyValuePair<string, byte[]> one in files)
                    {
                        same[one.Key] = GameForm.ToMotorsport4(one.Value);
                    }
                    files = same;
                    break;
                }
                if (family != CarbinFamily.Motorsport4)
                {
                    files = PartSource.ForMotorsport4(files, new List<string>(), new Dictionary<string, List<string>>(StringComparer.Ordinal), target.Models);
                    break;
                }
            }
            Func<string, byte[]> texture = delegate(string name) { return GameForm.Texture(read(name), name, family, target.Family); };
            CabinParts.Source source = new CabinParts.Source { Label = label, Models = files, File = texture, Settings = read("shadersettings.xml") };
            source.Interior = Picture(texture(InteriorAtlas.AtlasFile));
            source.Body = Picture(texture("nodamage.xds"));
            return source;
        }

        private static System.Drawing.Bitmap Picture(byte[] texture)
        {
            return (texture == null) ? null : new XdsTexture(texture).GetLevelBitmap(0);
        }

        // Add Boss Kit: a hub between a wheel that hangs in the air and the steering column (BossKit), part of the wheel.
        private void AddBossKit()
        {
            const string Title = "Add Boss Kit";
            string part = this.editSection ?? this.SelectedSectionName;
            if (this.zip == null || this.currentEntry == null || part == null || !part.StartsWith(CabinParts.Wheel, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Select a steering wheel in the tree first (steering_wheel, steering_wheela...).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string length;
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                this.CommitPartEdit(PartReload.Now);
                Dictionary<string, ForzaZip.Entry> files = new Dictionary<string, ForzaZip.Entry>();
                foreach (KeyValuePair<string, ForzaZip.Entry> file in this.CarModelFiles(this.zip, this.ModelFolder))
                {
                    files[file.Key] = file.Value;
                }
                ForzaZip.Entry cockpit;
                if (!files.TryGetValue("_cockpit", out cockpit) || !GameForm.Handles(this.zip.Read(cockpit)))
                {
                    MessageBox.Show(this, "This is for FM3, FM4, FH1 and FH2 cars with a cockpit.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                BossKit.Span? span = BossKit.Measure(new CarbinModel(this.zip.Read(cockpit), true), part);
                if (span == null || !span.Value.Found || span.Value.Gap < BossKit.Least)
                {
                    MessageBox.Show(this, (span == null) ? "The cockpit has no " + part + ", or no steering axis." : !span.Value.Found ? "There is nothing behind the middle of the wheel to reach. Is the wheel on its axis?"
                        : part + " reaches the steering column already.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                length = BossKit.Centimetres(span.Value.Gap);
                // every file made first, so that a problem in one changes none
                List<KeyValuePair<ForzaZip.Entry, byte[]>> made = new List<KeyValuePair<ForzaZip.Entry, byte[]>>();
                string folder = cockpit.Name.Substring(0, cockpit.Name.LastIndexOf('/') + 1);
                foreach (KeyValuePair<string, ForzaZip.Entry> file in files)
                {
                    byte[] with;
                    ForzaZip.Entry texture = this.zip.Find(folder + ((file.Key == "_cockpit") ? InteriorAtlas.AtlasFile : "nodamage.xds"));
                    using (System.Drawing.Bitmap picture = Picture((texture == null) ? null : this.zip.Read(texture)))
                    {
                        with = BossKit.AddTo(this.zip.Read(file.Value), part, file.Key.Length > 0, span.Value, picture);
                    }
                    if (with != null)
                    {
                        made.Add(new KeyValuePair<ForzaZip.Entry, byte[]>(file.Value, with));
                    }
                }
                foreach (KeyValuePair<ForzaZip.Entry, byte[]> file in made)
                {
                    this.zip.Replace(file.Key, file.Value);
                    this.RefreshEntryNode(file.Key);
                }
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message + "\n\nNothing was changed.", Title, MessageBoxButtons.OK, MessageBoxIcon.Hand);
                return;
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
            this.editSection = null;
            this.ReloadModelKeepingView();
            this.SetStatus(part + ": boss kit added, it fills " + length + " to the column   (Ctrl+Z: undo)");
        }

        // Wheel Back On Its Axis: the game turns a wheel around the car's own axis, so one moved aside by hand would swing around it. Each
        // model file has its axis.
        private void CentreWheel()
        {
            const string Title = "Wheel Back On Its Axis";
            string part = this.editSection ?? this.SelectedSectionName;
            if (this.zip == null || this.currentEntry == null || part == null || !part.StartsWith(CabinParts.Wheel, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Select a steering wheel in the tree first (steering_wheel, steering_wheela...).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<string> moved = new List<string>();
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                this.CommitPartEdit(PartReload.Now);
                foreach (KeyValuePair<string, ForzaZip.Entry> file in this.CarModelFiles(this.zip, this.ModelFolder))
                {
                    byte[] data = this.zip.Read(file.Value);
                    if (!GameForm.Handles(data))
                    {
                        MessageBox.Show(this, "This is for FM3, FM4, FH1 and FH2 cars.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    CarbinModel model = new CarbinModel(data, true);
                    Matrix move = CabinParts.Centred(model, part, file.Key.Length > 0);
                    if (move != Matrix.Identity)
                    {
                        model.TransformSection(part, move);
                        this.zip.Replace(file.Value, model.ToBytes());
                        this.RefreshEntryNode(file.Value);
                        moved.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0} {1:0.0} cm", PartImport.FileLabel(file.Key), move.Translation.Length() * 100));
                    }
                }
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Hand);
                return;
            }
            finally
            {
                Cursor.Current = Cursors.Default;
            }
            if (moved.Count > 0)
            {
                this.editSection = null;
                this.ReloadModelKeepingView();
            }
            this.SetStatus(part + ((moved.Count > 0) ? ": back on the steering axis (" + string.Join(", ", moved.ToArray()) + ")   (Ctrl+Z: undo)" : ": already on the steering axis"));
        }
    }
}
