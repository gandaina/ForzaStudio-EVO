namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.IO;

    // (RimPreviewControl, RimIconGpu; study: E:\DEV\fm4dev\RimPack\study\preview\REPORT.md)
    // A rim read for the preview and the shop icon.
    internal sealed class RimView
    {
        public string Name;
        public GameCarFiles.Place Place;
        public GameWheelModel Model;

        public double Inches
        {
            get { return (this.Model.RimRadius > GameWheelModel.Lip) ? (this.Model.RimRadius - GameWheelModel.Lip) * 2 / 0.0254 : 17; }
        }

        // The wheel at the origin, as a left one. The tyre's outside stays (823A7DE8): another rim takes it from the side wall.
        public GameCar.Wheel At(double inches)
        {
            GameCar.Wheel wheel = new GameCar.Wheel();
            wheel.Name = "LF";
            wheel.Front = true;
            wheel.Width = (this.Model.TireWidth > 0) ? this.Model.TireWidth : 0.225;
            wheel.RimDiameter = inches * 0.0254;
            double tire = (this.Model.TireRadius > 0) ? this.Model.TireRadius * 2 : 0.64;
            wheel.TireDiameter = Math.Max(tire, wheel.RimDiameter + (2 * 0.2 * wheel.Width));
            wheel.Aspect = (wheel.TireDiameter - wheel.RimDiameter) * 50 / wheel.Width;
            return wheel;
        }

        public int LodOf(int wanted)
        {
            for (int far = 0; far < 6; far++)
            {
                if (wanted + far < 6 && this.Model.HasLod(wanted + far)) { return wanted + far; }
                if (wanted - far >= 0 && this.Model.HasLod(wanted - far)) { return wanted - far; }
            }
            return wanted;
        }
    }

    // The wheels of one game without a car: GameCarFiles opened on the game's own tyre (any wheel archive), car name empty.
    internal sealed class RimFiles : IDisposable
    {
        public readonly GameCarFiles Files;
        private readonly ForzaZip model;

        public RimFiles(string gameRoot)
        {
            string wheels = Path.Combine(Path.Combine(gameRoot, "Media"), "wheels");
            string any = Path.Combine(wheels, "TireA.zip");
            this.model = GamePaths.OpenZip(File.Exists(any) ? any : Directory.GetFiles(wheels, "*.zip")[0]);
            this.Files = GameCarFiles.Open(ForzaZip.CreateLike(this.model), "", "", gameRoot);
        }

        // One of Media\wheels.
        public RimView Open(string media)
        {
            GameCarFiles.Place place = this.Files.Wheels(media, true);
            return (place != null) ? this.Read(media, place) : null;
        }

        // One in memory (RimPack.Rim.Files).
        public RimView Open(string media, Dictionary<string, byte[]> files)
        {
            GameCarFiles.Place place = new GameCarFiles.Place();
            place.Archive = ForzaZip.CreateLike(this.model);
            place.Folder = "wheels/" + media + "/";     // the pictures are kept by archive and folder
            place.Text = media;
            foreach (KeyValuePair<string, byte[]> file in files)
            {
                ForzaZip.Entry entry = new ForzaZip.Entry();
                entry.Name = place.Folder + file.Key;
                entry.Replacement = file.Value;
                place.Archive.Entries.Add(entry);
            }
            return this.Read(media, place);
        }

        // GameCarFiles.RimMaterial reads the game's Normal.xml into numbers again for every rim (50 - 80 ms): here once. FM2 has other files.
        private GameCarFiles.Numbers common;

        internal void ReadNumbers(RimView rim)
        {
            if (this.Files.Game == ForzaGame.Motorsport2 || this.Files.rimNumbers.ContainsKey(rim.Name))
            {
                return;
            }
            if (this.common == null)
            {
                this.common = new GameCarFiles.Numbers();
                this.common.Lay(this.Files.GameSettings("Normal.xml"));
            }
            GameCarFiles.Numbers own = new GameCarFiles.Numbers(), all = new GameCarFiles.Numbers();
            own.Lay(this.Files.SettingsFile(rim.Place, rim.Name + ".xml"));
            foreach (KeyValuePair<string, Dictionary<string, float[]>> entry in this.common.entries)
            {
                all.entries[entry.Key] = entry.Value;
            }
            foreach (KeyValuePair<string, Dictionary<string, float[]>> entry in own.entries)
            {
                Dictionary<string, float[]> before, both = new Dictionary<string, float[]>(StringComparer.Ordinal);
                if (all.entries.TryGetValue(entry.Key, out before))
                {
                    foreach (KeyValuePair<string, float[]> one in before) { both[one.Key] = one.Value; }
                }
                foreach (KeyValuePair<string, float[]> one in entry.Value) { both[one.Key] = one.Value; }
                all.entries[entry.Key] = both;
            }
            this.Files.rimNumbers[rim.Name] = all;
        }

        private RimView Read(string media, GameCarFiles.Place place)
        {
            ForzaZip.Entry entry = GameCarFiles.WheelModel(place, media);
            if (entry == null)
            {
                return null;
            }
            RimView view = new RimView();
            view.Name = media;
            view.Place = place;
            view.Model = this.Files.ReadWheel(entry.Name, place.Archive.Read(entry));
            return view;
        }

        // The wheel's meshes with their materials, sized. tire: the LOD 0 tyre, or the one LODs 1-5 carry.
        public void Meshes(RimView rim, int lod, double inches, bool withTire, Action<ForzaMesh, GameMaterial, Vector4[]> add)
        {
            this.ReadNumbers(rim);
            GameCar.Wheel wheel = rim.At(inches);
            foreach (GameWheelModel.Mesh mesh in rim.Model.Meshes)
            {
                if (mesh.Lod == lod && !GameWheelModel.IsBlur(mesh.Material) && (withTire || !GameWheelModel.IsTire(mesh.Material)))
                {
                    add(new ForzaMesh("rim_" + mesh.Material, mesh.Material, mesh.Indices, rim.Model.Size(mesh, wheel)), this.Files.RimMaterial(rim.Place, rim.Name, mesh.Material, lod, 'a'), mesh.Baked);
                }
            }
            if (lod != 0 || !withTire)
            {
                return;
            }
            GameCarFiles.Place place = this.Files.Wheels(this.Files.TireName('a'), true);
            if (place == null)
            {
                return;
            }
            if (this.tire == null)
            {
                ForzaZip.Entry entry = GameCarFiles.WheelModel(place, this.Files.TireName('a'));
                this.tire = this.Files.ReadWheel(entry.Name, place.Archive.Read(entry));
            }
            foreach (GameWheelModel.Mesh mesh in this.tire.Meshes)
            {
                if (mesh.Lod == 0)
                {
                    add(new ForzaMesh("tire_" + mesh.Material, mesh.Material, mesh.Indices, this.tire.SizeTire(mesh, wheel, rim.Model.LipRadius(wheel))), this.Files.TireMaterial(place, mesh.Material, 'a'), mesh.Baked);
                }
            }
        }

        // A run over many rims would keep every texture file (2 MB a rim, a 32-bit program).
        public void Forget(RimView rim)
        {
            string start = rim.Place.Archive.FilePath + "|" + rim.Place.Folder;
            foreach (string key in new List<string>(this.Files.bitmaps.Keys))
            {
                if (key.StartsWith(start, StringComparison.OrdinalIgnoreCase)) { this.Files.bitmaps.Remove(key); }
            }
            this.Files.rimNumbers.Remove(rim.Name);
        }

        private GameWheelModel tire;

        public void Dispose()
        {
            this.Files.Dispose();
        }
    }

}
