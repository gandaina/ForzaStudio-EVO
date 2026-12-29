namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // The game's title update as Xenia has it: content\...\<title id>\000B0000\tu..., beside the DLC folder (00000002). Its zip
    // (update:\media.zip) is laid out like the Media folder and wins over the game's files; FM4's, FH1's and FH2's have a
    // db/gamedb.slt of their own, so that one is the database the game reads, whichever game folder is started.
    public static class TitleUpdate
    {
        // The files of the update a caller wants, by name (lower case, "/"): db/gamedb.slt, stringtables/en/upgrades.str...
        // content: the game's DLC folder. Empty when no update is installed; the last package by name wins.
        public static Dictionary<string, byte[]> Read(string content, Predicate<string> wanted)
        {
            Dictionary<string, byte[]> found = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            string folder = (content == null) ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(content).TrimEnd('\\')), "000B0000");
            if (folder == null || !Directory.Exists(folder))
            {
                return found;
            }
            string[] files = Directory.GetFiles(folder);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                if (!StfsReader.IsPackage(file))
                {
                    continue;
                }
                StfsReader package = StfsReader.Open(file);
                foreach (string name in package.Files())
                {
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string inside = name, mount = "stfs:update|" + file + "|" + name;
                    ForzaZip.Mount(mount, delegate { return package.OpenFile(inside); });
                    ForzaZip zip = new ForzaZip(mount);
                    foreach (ForzaZip.Entry entry in zip.Entries)
                    {
                        string path = entry.Name.Replace('\\', '/').ToLowerInvariant();
                        if (!entry.IsDirectory && wanted(path))
                        {
                            found[path] = zip.Read(entry);
                        }
                    }
                }
            }
            return found;
        }

        public const string Database = "db/gamedb.slt";

        public static bool IsMerge(string path)
        {
            return path.StartsWith("db/patch/", StringComparison.Ordinal) && path.EndsWith("_merge.slt", StringComparison.Ordinal);
        }
    }
}
