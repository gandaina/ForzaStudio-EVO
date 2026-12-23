namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Forms;

    // The "Game view" button of the viewport bar: the whole car as the game mounts it, in its own window (GameViewForm).
    public partial class ArchiveEditorForm
    {
        private readonly List<GameViewForm> gameViews = new List<GameViewForm>();

        private ToolStripButton BuildGameViewButton()
        {
            ToolStripButton button = new ToolStripButton("Game view");
            button.ToolTipText = "The whole car as the game mounts it: rims, tires, positions and body kits from the database (Ctrl+G)";
            button.Click += delegate { this.OpenGameView(); };
            return button;
        }

        private void OpenGameView()
        {
            string name = (this.currentEntry != null) ? this.currentEntry.Name.ToLowerInvariant() : "";
            if (this.zip == null || !name.EndsWith(".carbin") || name.Contains("_caliper") || name.Contains("_rotor") || name.Contains("wheels/"))
            {
                this.SetStatus("Game view: open a car's .carbin first (main, _lod0 or _cockpit).");
                return;
            }
            ForzaGame game = GameInfo.Detect(this.GameRoot);
            if (game == ForzaGame.Unknown)
            {
                this.SetStatus("Game view: the car is not inside a game's folder.");
                return;
            }
            GameViewForm form = new GameViewForm(this.zip, this.currentEntry, this.ModelFolder, CarMediaName(this.currentEntry.Name), this.GameRoot);
            this.gameViews.Add(form);
            form.FormClosed += delegate
            {
                this.gameViews.Remove(form);
                form.Dispose();
            };
            form.Show(this);
        }
    }
}
