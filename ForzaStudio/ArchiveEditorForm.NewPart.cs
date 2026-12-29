namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    // New Part... of the PART tab (user 2026-12-16): a new bumper, skirts, hood or wing of the open car, in its models and in the shop.
    // The row goes where the open zip keeps the car's rows: the car's database copy (Open Car Model: Save writes the mod pack), or
    // the merge of a package's zip opened by itself (a body kit pack, a ported car).
    public partial class ArchiveEditorForm
    {
        private ForzaZip.Entry OpenMerge()
        {
            foreach (ForzaZip.Entry entry in this.zip.Entries)
            {
                string name = entry.Name.Replace('\\', '/');
                if (!entry.IsDirectory && !entry.IsDeleted && name.IndexOf("db/patch/", StringComparison.OrdinalIgnoreCase) >= 0 && name.EndsWith("_merge.slt", StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }
            return null;
        }

        // Another installed package that replaces this car with the mod packs' priority (a body kit): the game would show one of the two.
        private static string RivalPack(ModCar mod)
        {
            foreach (string folder in Directory.Exists(mod.Content) ? Directory.GetDirectories(mod.Content) : new string[0])
            {
                string zips = Path.Combine(Path.Combine(folder, "Media"), "DLCZips");
                foreach (string file in Directory.Exists(zips) ? Directory.GetFiles(zips, "*_pri_" + ModPack.Priority.ToString(CultureInfo.InvariantCulture) + ".zip") : new string[0])
                {
                    if (new ForzaZip(file).Entries.Exists(delegate(ForzaZip.Entry e) { return e.Name.Replace('\\', '/').StartsWith("media/cars/" + mod.Media + "/", StringComparison.OrdinalIgnoreCase); }))
                    {
                        return file;
                    }
                }
            }
            return null;
        }

        private void ShowNewPart()
        {
            const string Title = "New Part";
            if (this.zip == null || this.currentEntry == null || !this.currentEntry.Name.EndsWith(".carbin", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Open a car's model first (Open Car Model from the game's database).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string made = null, part = null;
            List<string> files = new List<string>();
            try
            {
                Cursor.Current = Cursors.WaitCursor;
                this.CommitPartEdit(PartReload.Now);
                byte[] shown = this.zip.Read(this.currentEntry);
                ForzaGame game = CarModelFolder.IsMotorsport2(shown) ? ForzaGame.Motorsport2 : CarbinModel.IsMotorsport3File(shown) ? ForzaGame.Motorsport3 : ForzaGame.Motorsport4;
                ModCar mod = ModCarOf(this.zip.FilePath);
                if (game == ForzaGame.Motorsport4 && GameForm.Family(shown) == CarbinFamily.Horizon)
                {
                    if (mod == null)
                    {
                        // a package's zip does not tell FH1 from FH2
                        MessageBox.Show(this, OnlyFromDatabase, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    game = GameInfo.Detect(mod.Root);
                }
                ForzaZip.Entry merge = (mod == null) ? this.OpenMerge() : null;
                if (mod == null && merge == null)
                {
                    MessageBox.Show(this, "A new part needs a row in the car's database, and this zip has none. Open the car with Open Car Model from the game's database: Save then writes a mod pack with the model and the row.",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string rival = (mod == null) ? null : RivalPack(mod);
                if (rival != null)
                {
                    MessageBox.Show(this, "An installed package already replaces this car:\n\n" + rival + "\n\nThe game would show that one or this mod pack, not both. Open that zip with File > Open, select the car's model in it and press New Part... there: the part joins what the package has.",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                string media = (mod != null) ? mod.Media : Path.GetFileName(this.ModelFolder.TrimEnd('/'));
                string root = (mod != null) ? mod.Root : GameInfo.ConfiguredFolder(game);
                if (root == null)
                {
                    MessageBox.Show(this, "Set the folder of " + GameInfo.Tag(game) + " first (Tools > Settings > Folders): the new part is checked against the game's database.", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                ForzaZip.Entry copy = (mod == null) ? null : this.zip.Find(ModCarDb.EntryName);
                byte[] database;
                if (copy != null)
                {
                    database = this.zip.Read(copy);
                }
                else if (mod != null)
                {
                    string modFile = ModPack.Find(mod.Content, mod.Media);
                    database = ModCarDb.Working(ModCarDb.Reference(mod.Root, mod.PackageFile, mod.Media, mod.Content), (modFile == null) ? null : ModPack.ReadMerge(modFile));
                }
                else
                {
                    database = ModCarDb.Working(ModCarDb.Reference(root, null, null, null), this.zip.Read(merge));
                }
                List<ForzaZip.Entry> targets = this.PartEditTargets(true);
                List<byte[]> models = new List<byte[]>();
                foreach (ForzaZip.Entry entry in targets)
                {
                    models.Add(this.zip.Read(entry));
                }
                List<KeyValuePair<long, string>> makers = new List<KeyValuePair<long, string>>();
                using (GameDatabase names = new GameDatabase(database))
                {
                    names.Strings = StringTable.Load(root, "EN");
                    foreach (object[] row in names.Sql.Query("SELECT Id, PartManufacturer FROM List_PartManufacturer WHERE Id <> 0").Rows)
                    {
                        string name = names.Text("List_PartManufacturer", "PartManufacturer", row[1]) ?? Convert.ToString(row[1], CultureInfo.InvariantCulture);     // FM2: plain text
                        if (!string.IsNullOrEmpty(name) && !name.StartsWith("_&", StringComparison.Ordinal))
                        {
                            makers.Add(new KeyValuePair<long, string>(Convert.ToInt64(row[0], CultureInfo.InvariantCulture), name));
                        }
                    }
                }
                makers.Sort(delegate(KeyValuePair<long, string> a, KeyValuePair<long, string> b) { return string.Compare(a.Value, b.Value, StringComparison.CurrentCultureIgnoreCase); });
                using (SqliteDatabase db = SqliteDatabase.FromBytes(database))
                using (NewPartForm form = new NewPartForm(media, db, models, makers))
                {
                    form.Icon = this.Icon;
                    if (form.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }
                    Cursor.Current = Cursors.WaitCursor;
                    string table;
                    Dictionary<string, object> values = NewPart.Row(form.Kind, db, NewPart.CarId(db, media), form.Letter, form.MakerId, form.Price, out table);
                    byte[] rows = NewPart.Insert((merge != null) ? this.zip.Read(merge) : database, db, table, values);
                    // everything is made before the first file of the zip changes
                    Dictionary<ForzaZip.Entry, byte[]> built = new Dictionary<ForzaZip.Entry, byte[]>();
                    for (int i = 0; i < targets.Count; i++)
                    {
                        byte[] model = NewPart.Add(models[i], form.Kind, form.From, form.Letter, form.Sign);
                        if (model != null)
                        {
                            built[targets[i]] = model;
                        }
                    }
                    foreach (KeyValuePair<ForzaZip.Entry, byte[]> one in built)
                    {
                        this.zip.Replace(one.Key, one.Value);
                        this.RefreshEntryNode(one.Key);
                        files.Add(one.Key.Name.Substring(one.Key.Name.LastIndexOf('/') + 1));
                    }
                    if (merge != null || copy != null)
                    {
                        this.zip.Replace(merge ?? copy, rows);
                        this.RefreshEntryNode(merge ?? copy);
                    }
                    else
                    {
                        string selected = this.currentEntry.Name;
                        this.zip.Add(ModCarDb.EntryName, rows);
                        this.PopulateTree();
                        this.SelectEntry(selected);
                    }
                    part = form.Kind.Parts[0];
                    made = part + form.Letter;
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
            this.editSection = null;
            this.ReloadModelKeepingView();
            TreeNode node = FindPart(this.tvModel.Nodes, made);
            if (node != null)
            {
                // the new part is seen in place of the others of its kind (bumperFa, bumperFrace...; not bumperFrameF)
                foreach (TreeNode other in node.Parent.Nodes)
                {
                    string ending = other.Text.StartsWith(part, StringComparison.Ordinal) ? other.Text.Substring(part.Length) : "";
                    if (other != node && (ending.Length == 1 || ending == "race"))
                    {
                        other.Checked = false;
                    }
                }
                node.Checked = true;
                this.tvModel.SelectedNode = node;
                node.EnsureVisible();
            }
            this.SetStatus(made + ": new part in " + string.Join(", ", files.ToArray()) + " and in the upgrade shop. Import OBJ... puts your model in it; Save writes it all.");
        }

        private static TreeNode FindPart(TreeNodeCollection nodes, string name)
        {
            foreach (TreeNode node in nodes)
            {
                TreeNode found = (IsPartNode(node) && node.Text == name) ? node : FindPart(node.Nodes, name);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }
    }
}
