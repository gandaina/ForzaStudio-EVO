namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;

    // The Game view of Forza Horizon 2 cars: what its database, files and default.xex do differently from FM4 (GameCar, GameCarFiles).
    // Read 2026-12-16: gamedb.slt has FM4's tables, columns and units (Data_Car has more of them), Shared.zip FM4's textures.xml and
    // ShaderSettings, the shader files all of FM4's techniques and the lamps' (below). default.xex was not read: where a rule is not
    // in a file (wheel centres, scales, which parts show, the tyre's letter by compound level) it is FM4's.
    internal sealed class GameCarFh2 : GameCar
    {
    }

    internal sealed class GameCarFilesFh2 : GameCarFiles
    {
        private const string Stripped = "stripped_";

        public GameCarFilesFh2(ForzaZip zip, string modelFolder, string media, string gameRoot)
            : base(ForzaGame.Horizon2, zip, modelFolder, Whole(media), gameRoot)
        {
        }

        // stripped_<car>.carbin has the parts without their vertices: the whole model is beside it.
        private static string Whole(string media)
        {
            return (media != null && media.StartsWith(Stripped, StringComparison.OrdinalIgnoreCase)) ? media.Substring(Stripped.Length) : media;
        }

        // A part a traffic car does not have: material <part>_LOD<n>, or the part's own name (fuel_max, speed_min...), on a 0.2 m cube
        // of 13 - 17 vertices. Some rims keep one triangle of tyre for the LOD they do not have.
        internal override bool IsPlaceholder(string part, string material, int vertices)
        {
            string name = material ?? "", own = part ?? "";
            if (own.Equals("wheela", StringComparison.OrdinalIgnoreCase) || own.Equals("wheelb", StringComparison.OrdinalIgnoreCase))
            {
                return true;        // the Mini's old wheels at the model's origin, "wheel" in the other cars
            }
            if (own.StartsWith("seat", StringComparison.OrdinalIgnoreCase) && vertices <= 17)
            {
                return true;        // the box truck's, with the material body
            }
            if (vertices > 24 || !name.StartsWith(own, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            string rest = name.Substring(own.Length);
            return (rest.Length == 0 && vertices >= 13 && (own.EndsWith("_max", StringComparison.OrdinalIgnoreCase) || own.EndsWith("_mid", StringComparison.OrdinalIgnoreCase) || own.EndsWith("_min", StringComparison.OrdinalIgnoreCase)))
                || (rest.Length == 5 && rest.StartsWith("_LOD", StringComparison.OrdinalIgnoreCase) && char.IsDigit(rest[4]));
        }

        // Media\wheels has tyres of their own for the Raptor and the Wrangler: Tire<letter><car>.
        internal override string TireName(char letter)
        {
            string own = base.TireName(letter) + this.Media;
            return (this.Wheels(own, true) != null) ? own : base.TireName(letter);
        }

        private static readonly HashSet<string> SecondGlass = new HashSet<string> { "window_2", "glass_2", "frontwindow", "frontwindow_2" };

        internal override GameMaterial Material(string material, ShaderTextures.Kind kind, System.Drawing.Color? caliperTint)
        {
            string name = (material ?? "").ToLowerInvariant();
            // `brake`, the disc of a third of the cars: no shader file has a technique of that name, black in the game too (the brakes'
            // fallback `missingBrake` writes black: FM3's default.xex).
            GameMaterial result = base.Material(material, kind, caliperTint);
            if (SecondGlass.Contains(name) && string.Equals(ShaderTextures.ForRace(this.GameRoot).TechniqueOf(name, kind), name, StringComparison.OrdinalIgnoreCase))
            {
                // window, glass with numbers of their own; the files list them with the see-through parts.
                result = Look(name.StartsWith("glass", StringComparison.Ordinal) ? "glass" : "window", name, this.CarNumbers().Of(name, ShaderTextures.ForRace(this.GameRoot).ConstantsOf(name)));
            }
            if (name.StartsWith("lights_gls_", StringComparison.Ordinal) && !result.PlainColour)
            {
                // A lamp and its glass in one mesh, drawn solid (the files list it with the opaque parts): the lamp's picture under a
                // polished surface.
                result.Glow = 0.12f;
                result.Rough = 0.3f;
            }
            return result;
        }

        // Two cars have lights.xds and no lights_LOD0.xds.
        public override GamePicture CarTexture(string material, ShaderTextures.Kind kind)
        {
            GamePicture picture = base.CarTexture(material, kind);
            return (picture == null && kind != ShaderTextures.Kind.Main) ? base.CarTexture(material, ShaderTextures.Kind.Main) : picture;
        }

        // A technique the game does not have is `missing`, black, on the wheels too.
        internal override GameMaterial RimMaterial(Place rim, string rimName, string material, int lod, char tire)
        {
            ShaderTextures table = ShaderTextures.ForRace(this.GameRoot);
            string name = (material ?? "").ToLowerInvariant();
            GameMaterial result = base.RimMaterial(rim, rimName, name.StartsWith("rim_", StringComparison.Ordinal) ? "rim" : material, lod, tire);
            if (table.Problem == null && !GameWheelModel.IsTire(name) && table.TechniqueOf(name, ShaderTextures.Kind.Main) == null)
            {
                return Missing();
            }
            return result;
        }

        private static GameMaterial Missing()
        {
            GameMaterial black = new GameMaterial();
            black.PlainColour = true;
            black.Tint = new Vector3(0.004f);
            return black;
        }

        // ---- lamps ----

        // technique, the constant with its colour (ShaderSettings.xml of the car, else Shared.zip's Normal.xml), what lights it, and
        // the colour when neither file gives one (the medians of FH1's and FH2's cars, DirectPorts\toFH1\lights).
        // The orange side lamps, the red daytime and fog lamps and the number plate's burn with the headlights: GameLamp.Tail.
        private static readonly object[][] Lamps =
        {
            new object[] { "oldhead", "OldHeadlightColor", GameLamp.Head, new Vector3(1.2f, 1.2f, 0.9f) },
            new object[] { "xenonhead", "XenonHeadlightColor", GameLamp.Head, new Vector3(1.2f, 1.2f, 2f) },
            new object[] { "hidhead", "HidHeadlightColor", GameLamp.Head, new Vector3(1.2f, 1.2f, 1.25f) },
            new object[] { "fullbeam", "FullbeamColor", GameLamp.Head, new Vector3(1f, 0.8f, 0.8f) },
            new object[] { "head_light", null, GameLamp.Head, Vector3.One },
            new object[] { "head_light2", null, GameLamp.Head, Vector3.One },
            new object[] { "drlwhite", "DRLWhiteColor", GameLamp.Head, new Vector3(1.2f) },
            new object[] { "drlwhiteswitch", "DRLWhiteColor", GameLamp.Head, new Vector3(1.2f) },
            new object[] { "drlinlwhite", "DRLWhiteColor", GameLamp.Head, new Vector3(1.2f) },
            new object[] { "drlinrwhite", "DRLWhiteColor", GameLamp.Head, new Vector3(1.2f) },
            new object[] { "drlorange", "DRLOrangeColor", GameLamp.Head, new Vector3(1.2f, 0.66f, 0f) },
            new object[] { "drlinlorange", "DRLOrangeColor", GameLamp.Head, new Vector3(1.2f, 0.66f, 0f) },
            new object[] { "drlinrorange", "DRLOrangeColor", GameLamp.Head, new Vector3(1.2f, 0.66f, 0f) },
            new object[] { "fogwhite", "FogWhiteColor", GameLamp.Head, new Vector3(1.2f, 1.2f, 1f) },
            new object[] { "drlred", "DRLRedColor", GameLamp.Tail, new Vector3(1f, 0f, 0f) },
            new object[] { "drlinlred", "DRLRedColor", GameLamp.Tail, new Vector3(1f, 0f, 0f) },
            new object[] { "drlinrred", "DRLRedColor", GameLamp.Tail, new Vector3(1f, 0f, 0f) },
            new object[] { "drlbrakered", "DRLRedColor", GameLamp.Brake, new Vector3(1f, 0f, 0f), true },
            new object[] { "drlbrakeorange", "DRLOrangeColor", GameLamp.Brake, new Vector3(1.2f, 0.66f, 0f), true },
            new object[] { "fogred", "FogRedColor", GameLamp.Tail, new Vector3(1f, 0f, 0f) },
            new object[] { "slorange", "SideLightsOrangeColor", GameLamp.Tail, new Vector3(1.2f, 0.66f, 0f) },
            new object[] { "slinlorange", "SideLightsOrangeColor", GameLamp.Tail, new Vector3(1.2f, 0.66f, 0f) },
            new object[] { "slinrorange", "SideLightsOrangeColor", GameLamp.Tail, new Vector3(1.2f, 0.66f, 0f) },
            new object[] { "numplate", "NumberPlateLightColor", GameLamp.Tail, Vector3.One },
            new object[] { "taillightst", "TailLightColor", GameLamp.Tail, new Vector3(1f, 0f, 0f) },
            new object[] { "taillight2s", "BrakeColor", GameLamp.Brake, new Vector3(1.5f, 0f, 0f), true },
            new object[] { "lindtailside", "BrakeColor", GameLamp.Brake, new Vector3(1.5f, 0f, 0f), true },
            new object[] { "rindtailside", "BrakeColor", GameLamp.Brake, new Vector3(1.5f, 0f, 0f), true },
            new object[] { "tail_light", "BrakeColor", GameLamp.Brake, new Vector3(1.25f, 0f, 0f) },
            new object[] { "tail_light2", "BrakeColor", GameLamp.Brake, new Vector3(1.25f, 0f, 0f) },
            new object[] { "tail_light_on", "BrakeColor", GameLamp.Brake, new Vector3(1.25f, 0f, 0f) },
            new object[] { "tail_light_lod0", "BrakeColor", GameLamp.Brake, new Vector3(1.25f, 0f, 0f) },
            new object[] { "brkreverse", "BrakeColor", GameLamp.Brake, new Vector3(1.25f, 0f, 0f) },
            new object[] { "brinl", "BrakeColor", GameLamp.Brake, new Vector3(1.25f, 0f, 0f) },
            new object[] { "brinr", "BrakeColor", GameLamp.Brake, new Vector3(1.25f, 0f, 0f) },
            new object[] { "reverse_light", "ReverseLightColor", GameLamp.Reverse, Vector3.One },
            new object[] { "reverse_light_lod0", "ReverseLightColor", GameLamp.Reverse, Vector3.One },
            new object[] { "indicator_left", "IndicatorLightColor", GameLamp.Indicator, new Vector3(1f, 0.28f, 0f) },
            new object[] { "indicator_right", "IndicatorLightColor", GameLamp.Indicator, new Vector3(1f, 0.28f, 0f) },
            new object[] { "linred", "IndicatorRedLightColor", GameLamp.Indicator, new Vector3(1f, 0f, 0f) },
            new object[] { "rinred", "IndicatorRedLightColor", GameLamp.Indicator, new Vector3(1f, 0f, 0f) },
        };

        internal override void SetLamp(GameMaterial result, string material, string technique, ShaderTextures.Kind kind)
        {
            string name = (technique ?? "").ToLowerInvariant();
            foreach (string prefix in new string[] { "cockpit_", "lights_gls_" })
            {
                name = name.StartsWith(prefix, StringComparison.Ordinal) ? name.Substring(prefix.Length) : name;
            }
            foreach (object[] lamp in Lamps)
            {
                if ((string) lamp[0] != name)
                {
                    continue;
                }
                result.Lamp = (GameLamp) lamp[2];
                result.LampColour = (Vector3) lamp[3];
                result.LampBoth = lamp.Length > 4;
                if (lamp[1] != null)
                {
                    result.LampColour = Three(this.CarNumbers().Of(technique, null).Tone((string) lamp[1], new Vector4(result.LampColour, 1f)));
                }
                return;
            }
        }

        // The records in the main model's header (docs\FH_vs_FM4_CARBIN.md section 8): u32 count at 0x154, then 32 bytes each.
        internal override List<GameLight> Lights()
        {
            List<GameLight> lights = new List<GameLight>();
            string file = this.Media + ".carbin";
            Place place = this.Car.Of(file);
            ForzaZip.Entry entry = place.Find(file);
            byte[] data = (entry != null) ? place.Archive.Read(entry) : null;
            if (data == null || data.Length < 0x158 || data[3] != 5)
            {
                return lights;
            }
            int count = (int) Word(data, 0x154);
            for (int i = 0; i < count && 0x158 + ((i + 1) * 0x20) <= data.Length; i++)
            {
                int at = 0x158 + (i * 0x20);
                GameLight light = new GameLight();
                // z is stored with the front positive, the model's is negative.
                light.Position = new Vector3(Real(data, at), Real(data, at + 4), -Real(data, at + 8));
                light.Direction = new Vector3(Short(data, at + 12), Short(data, at + 14), -Short(data, at + 16));
                light.Colour = new Vector3(Linear(data[at + 22]), Linear(data[at + 23]), Linear(data[at + 24]));
                light.Size = data[at + 25];         // strength or reach as stored: 179 the beam on the road, 57 position lamps, 10 - 38 the glow of the others
                switch (data[at + 21])
                {
                    case 1:
                        light.Lamp = (light.Direction.Z < 0) ? GameLamp.Head : GameLamp.Tail;
                        break;
                    case 2:
                        light.Lamp = GameLamp.Tail;     // beside taillightst on 227 records, 4 on 29; beside tail_light, the brakes' alone, on 90 and 170
                        break;
                    case 4:
                        light.Lamp = GameLamp.Brake;
                        break;
                    case 8:
                        light.Lamp = GameLamp.Indicator;
                        break;
                    case 0x10:
                        light.Lamp = GameLamp.Reverse;
                        break;
                }
                lights.Add(light);
            }
            return lights;
        }

        private static float Linear(byte value)
        {
            return (float) Math.Pow(value / 255.0, 2.2);
        }

        private static uint Word(byte[] data, int offset)
        {
            return (uint) ((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
        }

        private static float Real(byte[] data, int offset)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(Word(data, offset)), 0);
        }

        private static float Short(byte[] data, int offset)
        {
            return (short) ((data[offset] << 8) | data[offset + 1]) / 32767f;
        }
    }
}
