namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Windows.Forms;

    // Savegame Editor > Photos (user 2026-12-25: "come possiamo estrarre foto da savegame? (per tutti i giochi)", then "va integrato
    // in forza studio evo e deve essere compatibile con tutti i fm"): the photos a game saved in a Xenia profile, read only.
    //   content\<XUID>\<title id>\00000001\...   every folder but Headers and ForzaProfile
    // A file is a photo when it is a JPEG as it is (FM2 SavedPhotos\<n>\photo, FM4 photo\vs<n>\thumb) or when it opens as a save
    // container whose body is a JPEG (FM4 photo\vs<n>\image@...). The container is the profile's one with no "cmss" header:
    //   signature (HMAC-SHA1 20 bytes FM2/FM3, HMAC-SHA256 32 bytes after), u32 size ^ IV words, IV 16, AES-128-CBC body.
    // A key is tried only if the signature matches, so a wrong key never yields a wrong picture.
    // FM4 photo keys (found 2026-12-25 in default.xex right after the garage keys, checked on two real photos and their metadata):
    //   AES e32bd964ca78216a836a2ba8c5687d32 (rotation 1), HMAC e476...be66 (rotation 0), same derivation as the profile.
    // FM3: the two 16-byte keys after its garage keys, in FM4's order (not checked: no FM3 photo yet). FH1: pieces of the same
    // error message as its other keys (found 2027-01-02, checked on two photos). FH2: FH1's keys (not checked: no FH2 photo yet).
    // docs/SAVE_PHOTOS.md.
    public static class SavePhotos
    {
        public sealed class Photo
        {
            public string Folder;        // the folder that holds it
            public string Name;          // folder relative to the title folder
            public string FullPath;      // the biggest picture of the folder
            public byte[] Full;
            public byte[] Thumb;         // the smallest one, null when the folder holds one picture only
            public string Info = "";     // the readable text of the metadata file
            public string Key = "";      // plain, or the key that opened it
            public DateTime Time;
            public Size Size;

            public override string ToString()
            {
                return this.Name;
            }
        }

        private sealed class Key
        {
            public string Name;
            public byte[] Aes;
            public byte[] Mac;
            public bool Sha1;
        }

        private sealed class KeyHex
        {
            public string Name, Aes, Mac;
            public int AesRotation, AesStep, MacRotation, MacStep;

            public KeyHex(string name, string aes, int aesRotation, int aesStep, string mac, int macRotation, int macStep)
            {
                this.Name = name;
                this.Aes = aes;
                this.AesRotation = aesRotation;
                this.AesStep = aesStep;
                this.Mac = mac;
                this.MacRotation = macRotation;
                this.MacStep = macStep;
            }
        }

        // Photo keys first, then the profile's and the garage's (as SaveContainer derives them).
        private static readonly Dictionary<string, KeyHex[]> Keys = new Dictionary<string, KeyHex[]>
        {
            { "FM2", new[]
                {
                    new KeyHex("profile", "1e22866211760b113054097c1ebc59eb", 1, 0, "7ae7107e39cf3fff1d33876273698fdf", 0, 0),
                    new KeyHex("garage", "247ebdeab1d11151859dc0c8d202fa86", 3, 0, "ce8ece2798e95e26f8a79ed2a1f0e500", 2, 0),
                } },
            { "FM3", new[]
                {
                    new KeyHex("photo", "24cf3f5f381a3ed79bd170d713950d46", 1, 0, "fec443adfd4452bc3817d88cd2ac1cfe", 0, 0),
                    new KeyHex("photo (2)", "fec443adfd4452bc3817d88cd2ac1cfe", 1, 0, "24cf3f5f381a3ed79bd170d713950d46", 0, 0),
                    new KeyHex("profile", "2750379d348c47ae095aa3c471b12ed4", 1, 0, "8ff654fc40646a75688deee89e245858", 0, 0),
                    new KeyHex("garage", "2fb614ef196f8a449235b79de6648ce9", 3, 0, "ecf6ae8a8116f5a8fdbd1ffa651b1270", 2, 0),
                } },
            { "FM4", new[]
                {
                    new KeyHex("photo", "e32bd964ca78216a836a2ba8c5687d32", 1, 0, "e476ece40a9e7be2f4a85b6b15232f4cbc37d1f2acdc0b708e5bda756b89be66", 0, 0),
                    new KeyHex("profile", "b4eb7fb9a9ac0592ab8e42abcc61d0c0", 1, 0, "82f41a4f034565012f739c4d8e63a91fb92b9d4ee1119147d43cc6883fc7fc70", 0, 0),
                    new KeyHex("garage", "ba240e38e9fdb3c10d3a7f7901cdada4", 3, 0, "b60f93913c1c57112521600c6efb73b93136b3f8a5b16f567f0f3460d5161a6f", 2, 0),
                } },
            { "FH1", new[]
                {
                    new KeyHex("photo", "6869732074696d652e00556e61626c65", 5, 2, "20746865206f7468657220706c61796572277320636f6e736f6c652061742074", 4, 2),
                    new KeyHex("profile", "20756e61626c6520746f20636f6e6e65", -2, 2, "706c61796572277320636f6e736f6c6520617420746869732074696d652e0044", -4, 2),
                    new KeyHex("garage", "20617420746869732074696d652e0044", 3, 2, "637420746f20746865206f7468657220706c61796572277320636f6e736f6c65", 7, 2),
                } },
            { "FH2", new[]
                {
                    new KeyHex("photo", "6869732074696d652e00556e61626c65", 5, 2, "20746865206f7468657220706c61796572277320636f6e736f6c652061742074", 4, 2),
                    new KeyHex("profile", "20756e61626c6520746f20636f6e6e65", -2, 2, "706c61796572277320636f6e736f6c6520617420746869732074696d652e0044", -4, 2),
                    new KeyHex("garage", "20617420746869732074696d652e0044", 3, 2, "637420746f20746865206f7468657220706c61796572277320636f6e736f6c65", 7, 2),
                } },
        };

        private const int Largest = 16 * 1024 * 1024;

        // The title folder of a game in a profile: content\<XUID>\<title id>.
        public static string TitleFolder(string profileRoot, string game)
        {
            return Path.Combine(profileRoot, SaveGame.TitleId(game));
        }

        // Every photo of the game in the profile, newest first. problems: files that look like photos but did not open.
        public static List<Photo> Find(string profileRoot, string game, List<string> problems)
        {
            List<Photo> photos = new List<Photo>();
            string title = TitleFolder(profileRoot, game);
            if (!Directory.Exists(title))
            {
                return photos;
            }
            List<Key> keys = MakeKeys(game, Path.GetFileName(profileRoot.TrimEnd('\\')));
            foreach (string folder in Folders(title))
            {
                List<KeyValuePair<string, byte[]>> pictures = new List<KeyValuePair<string, byte[]>>();
                string info = "";
                string used = "";
                foreach (string file in Directory.GetFiles(folder))
                {
                    long length = new FileInfo(file).Length;
                    if (length < 64 || length > Largest)
                    {
                        continue;
                    }
                    byte[] raw = File.ReadAllBytes(file);
                    string keyName;
                    byte[] body = Open(raw, keys, out keyName);
                    bool metadata = Path.GetFileName(file).Equals("metadata", StringComparison.OrdinalIgnoreCase);
                    if (metadata)
                    {
                        info = Readable(body ?? raw);
                        continue;
                    }
                    if (body != null && IsJpeg(body))
                    {
                        pictures.Add(new KeyValuePair<string, byte[]>(file, body));
                        if (keyName != "plain")
                        {
                            used = keyName;
                        }
                    }
                    else if (body == null && problems != null && Path.GetFileName(file).StartsWith("image", StringComparison.OrdinalIgnoreCase))
                    {
                        problems.Add(file.Substring(title.Length + 1));
                    }
                }
                if (pictures.Count == 0)
                {
                    continue;
                }
                pictures.Sort(delegate(KeyValuePair<string, byte[]> a, KeyValuePair<string, byte[]> b) { return b.Value.Length.CompareTo(a.Value.Length); });
                Photo photo = new Photo();
                photo.Folder = folder;
                photo.Name = folder.Substring(title.Length).TrimStart('\\');
                if (photo.Name.StartsWith("00000001\\", StringComparison.Ordinal))
                {
                    photo.Name = photo.Name.Substring(9);      // the save slot every game uses
                }
                photo.FullPath = pictures[0].Key;
                photo.Full = pictures[0].Value;
                photo.Thumb = (pictures.Count > 1) ? pictures[pictures.Count - 1].Value : null;
                photo.Info = info;
                photo.Key = (used.Length > 0) ? used : "plain";
                photo.Time = File.GetLastWriteTime(photo.FullPath);
                photo.Size = JpegSize(photo.Full);
                photos.Add(photo);
            }
            photos.Sort(delegate(Photo a, Photo b) { return b.Time.CompareTo(a.Time); });
            return photos;
        }

        // The file name an exported photo gets: FM4_20261225_011620_vs2.jpg
        public static string ExportName(string game, Photo photo)
        {
            StringBuilder name = new StringBuilder();
            foreach (char c in photo.Name.Replace('\\', '_'))
            {
                name.Append((char.IsLetterOrDigit(c) || c == '_' || c == '-') ? c : '_');
            }
            return game + "_" + photo.Time.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + name + ".jpg";
        }

        // Writes the photos as JPEG files (the picture as the game saved it, no re-encoding); an existing name gets " (2)", ...
        public static List<string> Export(string game, IEnumerable<Photo> photos, string target)
        {
            List<string> written = new List<string>();
            Directory.CreateDirectory(target);
            foreach (Photo photo in photos)
            {
                string path = Path.Combine(target, ExportName(game, photo));
                for (int n = 2; File.Exists(path); n++)
                {
                    path = Path.Combine(target, Path.GetFileNameWithoutExtension(ExportName(game, photo)) + " (" + n + ").jpg");
                }
                File.WriteAllBytes(path, photo.Full);
                SaveGame.Require(SameBytes(File.ReadAllBytes(path), photo.Full), "The photo did not read back: " + path);
                written.Add(path);
            }
            return written;
        }

        // ---- reading ----

        private static IEnumerable<string> Folders(string title)
        {
            Stack<string> todo = new Stack<string>();
            todo.Push(title);
            while (todo.Count > 0)
            {
                string folder = todo.Pop();
                yield return folder;
                string[] subs;
                try
                {
                    subs = Directory.GetDirectories(folder);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                foreach (string sub in subs)
                {
                    string name = Path.GetFileName(sub);
                    if (folder == title && (name.Equals("Headers", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }
                    if (name.Equals("ForzaProfile", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Backup", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    todo.Push(sub);
                }
            }
        }

        private static List<Key> MakeKeys(string game, string xuid)
        {
            List<Key> keys = new List<Key>();
            KeyHex[] list;
            byte[] owner = SaveContainer.Hex(xuid);
            if (owner == null || owner.Length != 8 || !Keys.TryGetValue(game, out list))
            {
                return keys;
            }
            foreach (KeyHex k in list)
            {
                Key key = new Key();
                key.Name = k.Name;
                key.Aes = Derive(k.Aes, owner, k.AesRotation, k.AesStep);
                key.Mac = Derive(k.Mac, owner, k.MacRotation, k.MacStep);
                key.Sha1 = game == "FM2" || game == "FM3";
                keys.Add(key);
            }
            return keys;
        }

        private static byte[] Derive(string hex, byte[] owner, int rotation, int step)
        {
            byte[] data = SaveContainer.Hex(hex);
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte) (((data[i] ^ owner[(((i + rotation) % 8) + 8) % 8]) + step * i) & 255);
            }
            return data;
        }

        // The body of a file: itself when it is a JPEG, else the container opened with the first key whose signature matches.
        private static byte[] Open(byte[] raw, List<Key> keys, out string keyName)
        {
            keyName = "plain";
            if (IsJpeg(raw))
            {
                return raw;
            }
            int start = (raw.Length >= 8 && raw[0] == 'c' && raw[1] == 'm' && raw[2] == 's' && raw[3] == 's') ? 8 : 0;
            foreach (Key key in keys)
            {
                int h = start + (key.Sha1 ? 20 : 32);
                if (raw.Length < h + 36)
                {
                    continue;
                }
                uint size = 0;
                for (int i = 0; i < 5; i++)
                {
                    size ^= SaveContainer.BigEndian(raw, h + i * 4);
                }
                long end = h + 20 + (((long) size + 15) / 16) * 16;
                if (size == 0 || end > raw.Length)
                {
                    continue;
                }
                byte[] signature;
                using (HMAC hmac = key.Sha1 ? (HMAC) new HMACSHA1(key.Mac) : new HMACSHA256(key.Mac))
                {
                    signature = hmac.ComputeHash(raw, h, (int) (end - h));
                }
                if (!SaveContainer.Same(signature, 0, raw, start, h - start))
                {
                    continue;
                }
                byte[] plain;
                using (AesCryptoServiceProvider aes = new AesCryptoServiceProvider())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.None;
                    using (ICryptoTransform t = aes.CreateDecryptor(key.Aes, SaveContainer.Slice(raw, h + 4, 16)))
                    {
                        plain = t.TransformFinalBlock(raw, h + 20, (int) (end - h - 20));
                    }
                }
                keyName = key.Name;
                return SaveContainer.Slice(plain, 0, (int) size);
            }
            return null;
        }

        private static bool IsJpeg(byte[] data)
        {
            return data != null && data.Length > 4 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;
        }

        // Width and height from the first SOF marker; empty when not found.
        private static Size JpegSize(byte[] data)
        {
            int i = 2;
            while (i + 9 < data.Length)
            {
                if (data[i] != 0xFF)
                {
                    i++;
                    continue;
                }
                byte marker = data[i + 1];
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    return new Size((data[i + 7] << 8) | data[i + 8], (data[i + 5] << 8) | data[i + 6]);
                }
                if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7) || marker == 0xFF)
                {
                    i += (marker == 0xFF) ? 1 : 2;
                    continue;
                }
                i += 2 + ((data[i + 2] << 8) | data[i + 3]);
            }
            return Size.Empty;
        }

        // The runs of 4 or more printable characters (track, gamertag, ...).
        private static string Readable(byte[] data)
        {
            List<string> runs = new List<string>();
            StringBuilder run = new StringBuilder();
            foreach (byte b in data)
            {
                if (b >= 32 && b < 127)
                {
                    run.Append((char) b);
                    continue;
                }
                if (run.Length >= 4)
                {
                    runs.Add(run.ToString().Trim());
                }
                run.Length = 0;
            }
            if (run.Length >= 4)
            {
                runs.Add(run.ToString().Trim());
            }
            return string.Join(" | ", runs.ToArray());
        }

        private static bool SameBytes(byte[] a, byte[] b)
        {
            return a.Length == b.Length && SaveContainer.Same(a, 0, b, 0, a.Length);
        }
    }

    // The Photos page of the Savegame Editor: the pictures, a preview, Export.
    public sealed class SavePhotosTab
    {
        private readonly ListView list = new ListView();
        private readonly ImageList icons = new ImageList();
        private readonly PictureBox preview = new PictureBox();
        private readonly Label info = new Label();
        private readonly Button export = new Button();
        private readonly Button exportAll = new Button();
        private readonly Button open = new Button();
        private List<SavePhotos.Photo> photos = new List<SavePhotos.Photo>();
        private string game = "FM4";
        private string shown = "";

        public SavePhotosTab(TabPage page)
        {
            this.icons.ImageSize = new Size(160, 90);
            this.icons.ColorDepth = ColorDepth.Depth24Bit;
            this.list.View = View.LargeIcon;
            this.list.LargeImageList = this.icons;
            this.list.HideSelection = false;
            this.list.SetBounds(6, 10, 560, 456);
            this.list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
            this.list.SelectedIndexChanged += delegate { this.ShowSelected(); };
            this.list.DoubleClick += delegate { this.OpenSelected(); };

            this.preview.SizeMode = PictureBoxSizeMode.Zoom;
            this.preview.BackColor = Color.Black;
            this.preview.SetBounds(576, 10, 470, 264);
            this.preview.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            this.preview.DoubleClick += delegate { this.OpenSelected(); };
            this.info.SetBounds(576, 282, 470, 184);
            this.info.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            Setup(this.export, "Export...", 6, 474, 120, delegate { this.Export(false); });
            Setup(this.exportAll, "Export All...", 136, 474, 120, delegate { this.Export(true); });
            Setup(this.open, "Open Folder", 266, 474, 120, delegate { this.OpenFolder(); });
            this.export.Anchor = this.exportAll.Anchor = this.open.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            page.Controls.AddRange(new Control[] { this.list, this.preview, this.info, this.export, this.exportAll, this.open });
            this.Fill("");
        }

        // Reads the photos of a game in a profile (only when they changed: same profile and game = nothing to do).
        public void Show(string profileRoot, string game, bool again)
        {
            string key = (profileRoot ?? "") + "|" + game;
            if (!again && key == this.shown)
            {
                return;
            }
            this.shown = key;
            this.game = game;
            List<string> problems = new List<string>();
            string note = "";
            try
            {
                this.photos = (profileRoot == null) ? new List<SavePhotos.Photo>() : SavePhotos.Find(profileRoot, game, problems);
            }
            catch (Exception e)
            {
                this.photos = new List<SavePhotos.Photo>();
                note = "Could not read the photos: " + e.Message;
            }
            if (problems.Count > 0)
            {
                note = problems.Count + " photo(s) did not open (no " + game + " key matches): " + string.Join(", ", problems.ToArray());
            }
            this.Fill(note);
        }

        private void Fill(string note)
        {
            this.list.BeginUpdate();
            this.list.Items.Clear();
            foreach (Image old in this.icons.Images)
            {
                old.Dispose();
            }
            this.icons.Images.Clear();
            foreach (SavePhotos.Photo photo in this.photos)
            {
                this.icons.Images.Add(Icon(photo.Thumb ?? photo.Full));
                ListViewItem item = new ListViewItem(photo.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "  " + photo.Name, this.icons.Images.Count - 1);
                item.Tag = photo;
                this.list.Items.Add(item);
            }
            this.list.EndUpdate();
            if (this.list.Items.Count > 0)
            {
                this.list.Items[0].Selected = true;
            }
            else
            {
                this.SetPreview(null);
                this.info.Text = ((this.shown.Length == 0) ? "" : "No " + this.game + " photo in this profile. Photos are read from content\\<profile>\\"
                    + SaveGame.TitleId(this.game) + "\\.") + (note.Length > 0 ? "\r\n\r\n" + note : "");
            }
            if (note.Length > 0 && this.list.Items.Count > 0)
            {
                this.info.Text += "\r\n\r\n" + note;
            }
            this.UpdateButtons();
        }

        private void ShowSelected()
        {
            SavePhotos.Photo photo = this.Selected.Count > 0 ? this.Selected[0] : null;
            this.SetPreview(photo == null ? null : Picture(photo.Full));
            this.info.Text = (photo == null) ? "" : photo.Name + "\r\n"
                + photo.Size.Width + " x " + photo.Size.Height + ", " + (photo.Full.Length / 1024) + " KB, " + (photo.Key == "plain" ? "plain JPEG" : "opened with the " + photo.Key + " key") + "\r\n"
                + "Saved " + photo.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "\r\n"
                + (photo.Thumb != null ? "Thumbnail too (" + (photo.Thumb.Length / 1024) + " KB)\r\n" : "")
                + (photo.Info.Length > 0 ? "Metadata: " + photo.Info + "\r\n" : "")
                + photo.FullPath;
            this.UpdateButtons();
        }

        private List<SavePhotos.Photo> Selected
        {
            get
            {
                List<SavePhotos.Photo> chosen = new List<SavePhotos.Photo>();
                foreach (ListViewItem item in this.list.SelectedItems)
                {
                    chosen.Add((SavePhotos.Photo) item.Tag);
                }
                return chosen;
            }
        }

        private void UpdateButtons()
        {
            this.export.Enabled = this.list.SelectedItems.Count > 0;
            this.exportAll.Enabled = this.photos.Count > 0;
            this.open.Enabled = this.list.SelectedItems.Count > 0;
        }

        private void Export(bool all)
        {
            List<SavePhotos.Photo> chosen = all ? this.photos : this.Selected;
            if (chosen.Count == 0)
            {
                return;
            }
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Folder for the " + chosen.Count + " " + this.game + " photo(s) (JPEG, as the game saved them)";
                dialog.SelectedPath = AppSettings.Get("SavePhotos.Folder", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
                if (dialog.ShowDialog(this.list.FindForm()) != DialogResult.OK)
                {
                    return;
                }
                AppSettings.Set("SavePhotos.Folder", dialog.SelectedPath);
                try
                {
                    List<string> written = SavePhotos.Export(this.game, chosen, dialog.SelectedPath);
                    MessageBox.Show(this.list.FindForm(), written.Count + " photo(s) written to " + dialog.SelectedPath + ":\r\n" + string.Join("\r\n", written.ConvertAll<string>(Path.GetFileName).ToArray()),
                        "Photos", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception e)
                {
                    MessageBox.Show(this.list.FindForm(), e.Message, "Photos", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // Double click: the picture in the system viewer, from a copy in the temp folder.
        private void OpenSelected()
        {
            if (this.Selected.Count == 0)
            {
                return;
            }
            SavePhotos.Photo photo = this.Selected[0];
            string path = Path.Combine(Path.GetTempPath(), SavePhotos.ExportName(this.game, photo));
            File.WriteAllBytes(path, photo.Full);
            Process.Start(path);
        }

        private void OpenFolder()
        {
            if (this.Selected.Count > 0)
            {
                Process.Start("explorer.exe", "/select,\"" + this.Selected[0].FullPath + "\"");
            }
        }

        private void SetPreview(Image image)
        {
            Image old = this.preview.Image;
            this.preview.Image = image;
            if (old != null)
            {
                old.Dispose();
            }
        }

        private static Image Picture(byte[] jpeg)
        {
            using (MemoryStream stream = new MemoryStream(jpeg))
            using (Image image = Image.FromStream(stream))
            {
                return new Bitmap(image);
            }
        }

        private static Image Icon(byte[] jpeg)
        {
            Bitmap icon = new Bitmap(160, 90);
            using (Graphics g = Graphics.FromImage(icon))
            {
                g.Clear(Color.Black);
                try
                {
                    using (Image image = Picture(jpeg))
                    {
                        float scale = Math.Min(160f / image.Width, 90f / image.Height);
                        int w = (int) (image.Width * scale), h = (int) (image.Height * scale);
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(image, (160 - w) / 2, (90 - h) / 2, w, h);
                    }
                }
                catch (ArgumentException)
                {
                }
            }
            return icon;
        }

        private static void Setup(Button button, string text, int x, int y, int width, EventHandler click)
        {
            button.Text = text;
            button.SetBounds(x, y, width, 28);
            button.Click += click;
        }
    }
}
