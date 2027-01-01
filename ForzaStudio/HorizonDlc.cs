namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    // The official DLC packages of FH1 / FH2 installed in Xenia's content folder, read in place (StfsReader, the zips inside mounted as
    // streams, nothing extracted): their car ids and names, the largest value of every integer column of their merge databases, the
    // keys of their string tables and their zip entry names. A port into FH must take none of them (w6\fhdlc_FH1.txt: 21 FH1 packages,
    // 85 cars, ids 248..1686, Data_Car.str 516 keys). FH1 package layout: Media\<offer>.puboffer, Media\DLCZips\zipmount.xml +
    // stringtables.xml, <n>_pri_65.zip (media/cars/<car>/ and media/wheels/<w>/ as folders, media/db/patch/<n>000_merge.slt,
    // media/UI/Textures/Thumbnails, media/audio/cars/EngineTuning + CarModelTuning), StringTables_pri_<n>.zip.
    public sealed class HorizonDlc
    {
        public readonly Dictionary<long, string> Cars = new Dictionary<long, string>();
        public readonly Dictionary<string, HashSet<int>> Keys = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);   // "data_car" -> keys
        public readonly HashSet<string> Entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> max = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        public int Packages;

        // content: Xenia's ...\content\0000000000000000 (null: the CarPort.Xenia setting)
        public HorizonDlc(ForzaGame game, string content)
            : this(game, content, null)
        {
        }

        // without: a package file left out (the one a new pack replaces), or null
        public HorizonDlc(ForzaGame game, string content, string without)
        {
            uint title = (game == ForzaGame.Horizon2) ? 0x4D530AA4u : 0x4D5309C9u;
            if (string.IsNullOrEmpty(content))
            {
                content = AppSettings.Get("CarPort.Xenia", "");
            }
            string folder = string.IsNullOrEmpty(content) ? null : Path.Combine(Path.Combine(content, title.ToString("X8", CultureInfo.InvariantCulture)), "00000002");
            if (folder == null || !Directory.Exists(folder))
            {
                return;
            }
            foreach (string file in Directory.GetFiles(folder))
            {
                if (without != null && string.Equals(Path.GetFileName(file), Path.GetFileName(without), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                StfsReader package;
                try
                {
                    package = StfsReader.Open(file);
                }
                catch (Exception)
                {
                    continue;
                }
                if (package.TitleId != title)
                {
                    continue;
                }
                this.Packages++;
                foreach (string name in package.Files())
                {
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        this.ReadZip(package, file, name);
                    }
                    else
                    {
                        // a loose file of DLCZips\<n>_pri_65\Media (the sound banks) under the name it has in the game
                        int layer = name.IndexOf("_pri_", StringComparison.OrdinalIgnoreCase), media = (layer < 0) ? -1 : name.IndexOf("\\Media\\", layer, StringComparison.OrdinalIgnoreCase);
                        if (media > 0)
                        {
                            this.Entries.Add(name.Substring(media + 1).Replace('\\', '/').ToLowerInvariant());
                        }
                    }
                }
            }
        }

        private void ReadZip(StfsReader package, string file, string name)
        {
            string mount = "stfs:\\" + Path.GetFileName(file) + "\\" + name;
            string relative = name;
            ForzaZip.Mount(mount, delegate { return package.OpenFile(relative); });
            ForzaZip zip;
            try
            {
                zip = new ForzaZip(mount);
            }
            catch (Exception)
            {
                return;
            }
            foreach (ForzaZip.Entry entry in zip.Entries)
            {
                string n = entry.Name.ToLowerInvariant();
                this.Entries.Add(n);
                if (n.EndsWith("_merge.slt"))
                {
                    this.ReadMerge(zip.Read(entry));
                }
                else if (n.EndsWith(".str"))
                {
                    try
                    {
                        string table = Path.GetFileNameWithoutExtension(n);
                        HashSet<int> keys;
                        if (!this.Keys.TryGetValue(table, out keys))
                        {
                            keys = new HashSet<int>();
                            this.Keys[table] = keys;
                        }
                        foreach (int key in StringTable.Parse(zip.Read(entry)).Keys)
                        {
                            keys.Add(key);
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        private void ReadMerge(byte[] data)
        {
            using (SqliteDatabase merge = SqliteDatabase.FromBytes(data))
            {
                Dictionary<string, List<string>> schema = DbIds.Schema(merge);
                if (schema.ContainsKey("Data_Car"))
                {
                    foreach (object[] row in merge.Query("SELECT Id, MediaName FROM Data_Car").Rows)
                    {
                        this.Cars[Convert.ToInt64(row[0], CultureInfo.InvariantCulture)] = Convert.ToString(row[1], CultureInfo.InvariantCulture);
                    }
                }
                foreach (KeyValuePair<string, List<string>> table in schema)
                {
                    foreach (string column in table.Value)
                    {
                        object top;
                        try
                        {
                            top = merge.Scalar("SELECT max(" + SqliteDatabase.Quote(column) + ") FROM " + SqliteDatabase.Quote(table.Key) + " WHERE typeof(" + SqliteDatabase.Quote(column) + ") = 'integer'");
                        }
                        catch (Exception)
                        {
                            continue;
                        }
                        if (top == null || top is DBNull)
                        {
                            continue;
                        }
                        long value = Convert.ToInt64(top, CultureInfo.InvariantCulture);
                        long old;
                        string key = table.Key + "." + column;
                        if (!this.max.TryGetValue(key, out old) || value > old)
                        {
                            this.max[key] = value;
                        }
                    }
                }
            }
        }

        // The largest value of table.column in the installed packages (0 when none).
        public long Max(string table, string column)
        {
            long value;
            return this.max.TryGetValue(table + "." + column, out value) ? value : 0;
        }

        public bool KeyUsed(string table, int key)
        {
            HashSet<int> keys;
            return this.Keys.TryGetValue(table, out keys) && keys.Contains(key);
        }
    }
}
