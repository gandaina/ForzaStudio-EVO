namespace ForzaStudio
{
    using System;
    using System.Windows.Forms;

    // Cars > Rim pack (rims in the shop) for: FM2...FH2 (RimPackForm).
    public partial class ArchiveEditorForm
    {
        private void ShowRimPack(ForzaGame game)
        {
            const string Title = "Rim Pack";
            string root = GameInfo.ConfiguredFolder(game);
            if (root == null)
            {
                MessageBox.Show(this, "Set the " + GameInfo.Name(game) + " folder first (Tools > Settings > Folders).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            RimPack pack;
            this.Cursor = Cursors.WaitCursor;
            try
            {
                pack = new RimPack(root, RimContent(game));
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
            using (pack)
            using (RimPackForm form = new RimPackForm(pack))
            {
                form.ShowDialog(this);
            }
        }

        // Xenia's content folder of the game, also when Xenia has not made it yet (no DLC installed); null: Xenia is not set.
        private static string RimContent(ForzaGame game)
        {
            string xenia = AppSettings.Get("CarPort.Xenia", "");
            return InstalledDlc.ContentFolder(game) ?? ((xenia.Length > 0 && System.IO.Directory.Exists(xenia))
                ? DlcPackage.XeniaContent(xenia, InstalledDlc.TitleId(game).ToString("X8", System.Globalization.CultureInfo.InvariantCulture)) : null);
        }
    }
}
