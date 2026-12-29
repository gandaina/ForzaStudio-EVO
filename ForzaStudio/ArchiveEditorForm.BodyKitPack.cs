namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Windows.Forms;

    // Cars > Body kit pack for: FM3, FM4, FH1, FH2 (BodyKitPackForm).
    public partial class ArchiveEditorForm
    {
        private void ShowBodyKitPack(ForzaGame game)
        {
            const string Title = "Body Kit Pack";
            string root = GameInfo.ConfiguredFolder(game), content = RimContent(game);
            if (root == null)
            {
                MessageBox.Show(this, "Set the " + GameInfo.Name(game) + " folder first (Tools > Settings > Folders).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            BodyKitPack pack;
            List<RimPack.Maker> makers;
            this.Cursor = Cursors.WaitCursor;
            try
            {
                pack = new BodyKitPack(root, content, game);
                using (RimPack rims = new RimPack(root, content))
                {
                    makers = rims.Makers;
                }
            }
            catch (Exception e)
            {
                MessageBox.Show(this, e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
            List<SaveCatalog.Entry> cars = null;
            using (BodyKitPackForm form = new BodyKitPackForm(pack, makers, delegate { return cars = cars ?? KitCars(pack, root, content); }))
            {
                form.ShowDialog(this);
            }
        }

        // The cars a kit can be made for: in the database, with their models in the game folder or in an installed package.
        internal static List<SaveCatalog.Entry> KitCars(BodyKitPack pack, string root, string content)
        {
            HashSet<string> atHand = pack.CarsAtHand();
            List<SaveCatalog.Entry> cars = new List<SaveCatalog.Entry>();
            string packages = (content == null) ? null : Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(content).TrimEnd('\\')));
            using (SaveCatalog catalog = SaveCatalog.Load(RimPack.Tag(pack.Game), root, packages, null))
            {
                foreach (SaveCatalog.Entry car in catalog.Cars.Values)
                {
                    if (atHand.Contains(car.Media))
                    {
                        cars.Add(car);
                    }
                }
            }
            return cars;
        }

        // The body kit pack installed for a car (its name), or null: a mod pack of the same car would hide it, or be hidden.
        private static string KitPackOf(string content, string media)
        {
            foreach (KeyValuePair<string, Dictionary<string, string>> pack in ModPack.List(content))
            {
                string car;
                if (pack.Value.TryGetValue(BodyKitPack.CarKey, out car) && car.Equals(media, StringComparison.OrdinalIgnoreCase))
                {
                    return pack.Value["car"];
                }
            }
            return null;
        }
    }
}
