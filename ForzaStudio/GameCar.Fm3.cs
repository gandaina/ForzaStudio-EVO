namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;
    using System.IO;

    // The Game view of Forza Motorsport 3 cars: what its database, files and default.xex do differently from FM4 (GameCar,
    // GameCarFiles).
    //   - rows: every table and column GameCar reads is in FM3's gamedb.slt with the same meaning. The game's own functions for
    //     the wheel centres, the sizes and the exhausts were not looked for in FM3's default.xex: FM4's rules are used.
    //   - files: Media\Cars\Shared and Media\Cars\ShaderSettings are loose folders; brakes have no _LOD0 in their name and are in
    //     the .carbin form of the others (type 1); wheels have no sizes in their header, GameWheelModel measures their LOD 1.
    //   - shaders: Media\Shaders\Cars\shaders_v11.fxobj (ShaderTextures), another fresnel and blended lamp glass.
    internal sealed class GameCarFm3 : GameCar
    {
    }

    internal sealed class GameCarFilesFm3 : GameCarFiles
    {
        private Place shared, settings;

        public GameCarFilesFm3(ForzaZip zip, string modelFolder, string media, string gameRoot)
            : base(ForzaGame.Motorsport3, zip, modelFolder, media, gameRoot)
        {
        }

        private Place Folder(string name, ref Place place)
        {
            if (place == null && this.GameRoot != null)
            {
                string path = Path.Combine(Path.Combine(Path.Combine(this.GameRoot, "Media"), "Cars"), name);
                if (Directory.Exists(path))
                {
                    place = new Place();
                    place.Archive = ForzaZip.OpenFolder(path);
                    place.Text = name;
                }
            }
            return place;
        }

        internal override Place Shared()
        {
            return this.Folder("Shared", ref this.shared);
        }

        internal override ShaderSettings GameSettings(string file)
        {
            return this.SettingsFile(this.Folder("ShaderSettings", ref this.settings), file);
        }

        // FM3's header ends with: the emitters (140 bytes each), CDriverControls (its version, 16 vectors), then 0xA8 bytes (4 gauges, not 15).
        internal override int DriverVectors(CarbinModel model)
        {
            int at = (model.Head != null) ? model.Head.Length - 0x1AC : -1;
            return (at > 0 && ReadWord(model.Head, at) == 3) ? at + 4 : -1;
        }

        private static int ReadWord(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }

        internal override string BrakeSuffix(string kind, string corner)
        {
            return "_" + kind + corner;
        }

        internal override GameMaterial Look(string material, string technique, Values v)
        {
            GameMaterial m = base.Look(material, technique, v);
            if (v.Has("FresnelMin"))
            {
                // clamp(FresnelScale * (1 - N.V)^FresnelPower, FresnelMin, FresnelMax), times a cube map the dampners take down to
                // StaticEnvLightmapDampner in the shade. This renderer has one curve: the same start and the same end.
                float damp = MathHelper.Clamp(1f - (v.Get("StaticEnvLightmapDampner", 0f) * 0.5f), 0.3f, 1f);
                m.Coat = MathHelper.Clamp(v.Get("FresnelMax", 1f) * Math.Min(1f, v.Get("FresnelScale", 1f)), 0f, 1f);
                m.CoatBase = MathHelper.Clamp(v.Get("FresnelMin", 0f) * damp * 0.45f, 0.02f, 0.3f);
                m.Mirrored = MathHelper.Clamp(v.Get("CubeScale", 1f) * damp, 0.3f, 1.5f);
                if (m.Painted)
                {
                    // SpecularAmount 1.4, power 75: the lamps' shine on the lacquer, which the coat already mirrors. FM4 has 0 here.
                    m.Shine = 0.02f;
                }
            }
            if (technique.StartsWith("detail_glass", StringComparison.Ordinal) && m.Filter)
            {
                // Not FM4's filter: the lamp's picture times GlassColor, as opaque as the larger of the two alphas, up to GlassMaxOpacity.
                Vector4 glass = v.Tone("GlassColor", new Vector4(0.7f, 0.7f, 0.7f, 0.6f));
                m.Filter = false;
                m.AlphaIsOpacity = true;
                m.Tint = new Vector3(glass.X, glass.Y, glass.Z);
                m.Opacity = MathHelper.Clamp(glass.W, 0f, 1f);
                m.MaxOpacity = v.Get("GlassMaxOpacity", 0.7f);
                m.Light = 1f;
                m.Dark = 0f;
            }
            if (technique == "black" || technique == "cockpit_black" || technique == "wheel_black")
            {
                // The pixel shader writes a constant: nothing else is drawn, as with `missing`.
                m.PlainColour = true;
                m.Tint = new Vector3(0.004f);
                m.Rough = 0.85f;
            }
            foreach (string name in new string[] { "BottomColor", "FinalScale", "WhiteBrakeColor", "CockpitGaugeColor", "TintColor" })
            {
                if (v.Has(name))
                {
                    Vector4 colour = v.Tone(name, Vector4.One);
                    m.Tint *= new Vector3(colour.X, colour.Y, colour.Z);
                }
            }
            m.PlainColour = m.PlainColour || v.Has("BottomColor") || v.Has("CockpitGaugeColor");
            if (technique == "gauge_red")
            {
                m.PlainColour = true;
                m.Tint = new Vector3(0.25f, 0f, 0f);
            }
            return m;
        }

        // A technique the game does not have: its `missing`, black (missingTire and missingBrake are the same).
        private GameMaterial Known(GameMaterial result, string material, ShaderTextures.Kind kind)
        {
            ShaderTextures table = ShaderTextures.ForRace(this.GameRoot);
            if (table.Problem != null || table.TechniqueOf(material, kind) != null)
            {
                return result;
            }
            GameMaterial black = new GameMaterial();
            black.PlainColour = true;
            black.Tint = new Vector3(0.004f);
            return black;
        }

        internal override GameMaterial Material(string material, ShaderTextures.Kind kind, System.Drawing.Color? caliperTint)
        {
            return this.Known(base.Material(material, kind, caliperTint), (material ?? "").ToLowerInvariant(), kind);
        }

        internal override GameMaterial RimMaterial(Place rim, string rimName, string material, int lod, char tire)
        {
            string name = (material ?? "").ToLowerInvariant();
            GameMaterial result = base.RimMaterial(rim, rimName, material, lod, tire);
            if (GameWheelModel.IsTire(name))
            {
                result.Tint *= 0.55f;       // tireA0.xds is twice as light as FM4's: by eye, as the LOD 0 tyre
            }
            return this.Known(result, name, ShaderTextures.Kind.Main);
        }

        internal override GameMaterial TireMaterial(Place tire, string material, char letter)
        {
            return this.Known(base.TireMaterial(tire, material, letter), (material ?? "").ToLowerInvariant(), ShaderTextures.Kind.Main);
        }

        // The pixel shaders add the lamp's picture x BrakeColor (ReverseLightColor) x brakeReverseAmount. FM3 has no other lamp that
        // lights up: head_light and the indicators are only their picture.
        internal override void SetLamp(GameMaterial result, string material, string technique, ShaderTextures.Kind kind)
        {
            bool brake = technique.StartsWith("tail_light", StringComparison.OrdinalIgnoreCase);
            if (!brake && !technique.StartsWith("reverse_light", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            ShaderTextures table = ShaderTextures.ForRace(this.GameRoot);
            Values v = this.CarNumbers().Of(technique, (table.Problem == null) ? table.ConstantsOf(technique) : null);
            Vector4 colour = brake ? v.Tone("BrakeColor", new Vector4(3.6f, 0f, 0f, 0f)) : v.Tone("ReverseLightColor", new Vector4(4.5f, 4.5f, 4.5f, 1f));
            result.Lamp = brake ? GameLamp.Brake : GameLamp.Reverse;
            result.LampColour = new Vector3(colour.X, colour.Y, colour.Z);
        }
    }
}
