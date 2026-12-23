namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;

    // The Game view of Forza Horizon cars. Its gamedb.slt has FM4's tables and columns (2026-12-16: the 12 tables GameCar reads were
    // compared, only Data_Car has more), its wheels, tyres and Shared.zip\textures.xml are laid out as FM4's, so the mounting rules
    // are FM4's; they were read in FM4's default.xex and not looked for again in FH1's.
    internal sealed class GameCarFh1 : GameCar
    {
    }

    internal sealed class GameCarFilesFh1 : GameCarFiles
    {
        public GameCarFilesFh1(ForzaZip zip, string modelFolder, string media, string gameRoot)
            : base(ForzaGame.Horizon1, zip, modelFolder, Whole(media), gameRoot)
        {
        }

        // stripped_<car>.carbin beside each model holds no vertices: the car is the one without the prefix.
        private static string Whole(string media)
        {
            const string Stripped = "stripped_";
            return (media != null && media.StartsWith(Stripped, StringComparison.OrdinalIgnoreCase)) ? media.Substring(Stripped.Length) : media;
        }

        // The traffic cars' close-up files: a box of 17 vertices for each part, rims of 3.
        internal override int StandInVertices
        {
            get { return 24; }
        }

        // FOR_SVTRaptor_12 and JEE_Wrangler_12 have tyres of their own, wheels\TireA<car>: named after the letter and the car.
        public override Place Wheels(string name, bool optional)
        {
            if (name != null && name.Length == 5 && name.StartsWith("Tire", StringComparison.OrdinalIgnoreCase))
            {
                Place own = base.Wheels(name + this.Media, true);
                if (own != null)
                {
                    return own;
                }
            }
            return base.Wheels(name, optional);
        }

        // ---- materials ----

        internal override GameMaterial RimMaterial(Place rim, string rimName, string material, int lod, char tire)
        {
            return this.Known(base.RimMaterial(rim, rimName, material, lod, tire), material);
        }

        internal override GameMaterial TireMaterial(Place tire, string material, char letter)
        {
            return this.Known(base.TireMaterial(tire, material, letter), material);
        }

        // As Material does for the car: no technique of that name in the game, its `missing` one is black.
        private GameMaterial Known(GameMaterial result, string material)
        {
            ShaderTextures table = ShaderTextures.ForRace(this.GameRoot);
            if (table.Problem != null || table.TechniqueOf((material ?? "").ToLowerInvariant(), ShaderTextures.Kind.Main) != null)
            {
                return result;
            }
            GameMaterial black = new GameMaterial();
            black.PlainColour = true;
            black.Tint = new Vector3(0.004f);
            return black;
        }

        // ---- lamps ----

        internal override void SetLamp(GameMaterial result, string material, string technique, ShaderTextures.Kind kind)
        {
            Fh1Lamps.Set(result, technique, delegate(string constant, Vector4 standard)
            {
                return this.CarNumbers().Of(technique, null).Tone(constant, standard);
            });
        }

        internal override List<GameLight> Lights()
        {
            string name = this.Media + ".carbin";
            Place place = this.Car.Of(name);
            ForzaZip.Entry entry = place.Find(name);
            return (entry != null) ? Fh1Lamps.Read(place.Archive.Read(entry)) : new List<GameLight>();
        }
    }

    // The lamps of FH1 (FH2 has the same techniques and light records).
    internal static class Fh1Lamps
    {
        private sealed class Rule
        {
            public readonly string Technique, Constant;
            public readonly GameLamp Lamp;
            public readonly Vector4 Standard;       // when the car's settings have no colour: the median of the cars that do

            public Rule(string technique, GameLamp lamp, string constant, float r, float g, float b)
            {
                this.Technique = technique;
                this.Lamp = lamp;
                this.Constant = constant;
                this.Standard = new Vector4(r, g, b, 1f);
            }
        }

        // Technique and the constant its pixel shader multiplies the lamp's picture with (read in shaders_v16.fxobj).
        private static readonly Rule[] Rules =
        {
            new Rule("oldhead", GameLamp.Head, "OldHeadlightColor", 1.2f, 1.2f, 0.9f),
            new Rule("xenonhead", GameLamp.Head, "XenonHeadlightColor", 1.2f, 1.2f, 2f),
            new Rule("hidhead", GameLamp.Head, "HidHeadlightColor", 1.2f, 1.2f, 1.25f),
            new Rule("fullbeam", GameLamp.Head, "FullbeamColor", 1.2f, 1.2f, 1.2f),
            new Rule("head_light", GameLamp.Head, null, 1.2f, 1.2f, 1.2f),
            new Rule("head_light2", GameLamp.Head, null, 1.2f, 1.2f, 1.2f),
            new Rule("fogwhite", GameLamp.Head, "FogWhiteColor", 1.5f, 1.25f, 0.75f),
            new Rule("drlwhite", GameLamp.Head, "DRLWhiteColor", 1.2f, 1.2f, 1.2f),
            new Rule("drlwhiteswitch", GameLamp.Head, "DRLWhiteColor", 1.2f, 1.2f, 1.2f),
            new Rule("drlinlwhite", GameLamp.Head, "DRLWhiteColor", 1.2f, 1.2f, 1.2f),
            new Rule("drlinrwhite", GameLamp.Head, "DRLWhiteColor", 1.2f, 1.2f, 1.2f),
            new Rule("drlorange", GameLamp.Head, "DRLOrangeColor", 1.2f, 0.66f, 0f),
            new Rule("drlinlorange", GameLamp.Head, "DRLOrangeColor", 1.2f, 0.66f, 0f),
            new Rule("drlinrorange", GameLamp.Head, "DRLOrangeColor", 1.2f, 0.66f, 0f),
            new Rule("drlbrakeorange", GameLamp.Head, "DRLOrangeColor", 1.2f, 0.66f, 0f),
            new Rule("slorange", GameLamp.Head, "SideLightsOrangeColor", 1.2f, 0.66f, 0f),
            new Rule("slinlorange", GameLamp.Head, "SideLightsOrangeColor", 1.2f, 0.66f, 0f),
            new Rule("slinrorange", GameLamp.Head, "SideLightsOrangeColor", 1.2f, 0.66f, 0f),
            new Rule("drlred", GameLamp.Tail, "DRLRedColor", 1f, 0f, 0f),
            new Rule("drlinlred", GameLamp.Tail, "DRLRedColor", 1f, 0f, 0f),
            new Rule("drlinrred", GameLamp.Tail, "DRLRedColor", 1f, 0f, 0f),
            new Rule("fogred", GameLamp.Tail, "FogRedColor", 1f, 0f, 0f),
            new Rule("taillightst", GameLamp.Tail, "TailLightColor", 1f, 0f, 0f),
            new Rule("numplate", GameLamp.Tail, "NumberPlateLightColor", 0.8f, 0.8f, 0.6f),
            new Rule("tail_light", GameLamp.Brake, "BrakeColor", 1.25f, 0f, 0f),
            new Rule("tail_light2", GameLamp.Brake, "BrakeColor", 1.25f, 0f, 0f),
            new Rule("tail_light_on", GameLamp.Brake, "BrakeColor", 1.25f, 0f, 0f),
            new Rule("tail_light_lod0", GameLamp.Brake, "BrakeColor", 1.25f, 0f, 0f),
            new Rule("brinl", GameLamp.Brake, "BrakeColor", 1.25f, 0f, 0f),
            new Rule("brinr", GameLamp.Brake, "BrakeColor", 1.25f, 0f, 0f),
            new Rule("brkreverse", GameLamp.Brake, "BrakeColor", 1.25f, 0f, 0f),
            new Rule("drlbrakered", GameLamp.Brake, "DRLRedColor", 1.25f, 0f, 0f),
            new Rule("taillight2s", GameLamp.Brake, "BrakeColor", 1.5f, 0f, 0f),
            new Rule("lindtailside", GameLamp.Brake, "BrakeColor", 1.5f, 0f, 0f),
            new Rule("rindtailside", GameLamp.Brake, "BrakeColor", 1.5f, 0f, 0f),
            new Rule("reverse_light", GameLamp.Reverse, "ReverseLightColor", 1f, 1f, 1f),
            new Rule("reverse_light_lod0", GameLamp.Reverse, "ReverseLightColor", 1f, 1f, 1f),
            new Rule("indicator_left", GameLamp.Indicator, "IndicatorLightColor", 3f, 0.7f, 0f),
            new Rule("indicator_right", GameLamp.Indicator, "IndicatorLightColor", 3f, 0.7f, 0f),
            new Rule("linred", GameLamp.Indicator, "IndicatorRedLightColor", 1.5f, 0f, 0f),
            new Rule("rinred", GameLamp.Indicator, "IndicatorRedLightColor", 1.5f, 0f, 0f),
        };

        public delegate Vector4 Setting(string constant, Vector4 standard);

        public static void Set(GameMaterial result, string technique, Setting setting)
        {
            string name = (technique ?? "").ToLowerInvariant();
            // lights_gls_<lamp>: the same lamp behind its own glass.
            if (name.StartsWith("lights_gls_", StringComparison.Ordinal))
            {
                name = name.Substring(11);
            }
            foreach (Rule rule in Rules)
            {
                if (rule.Technique != name)
                {
                    continue;
                }
                Vector4 colour = (rule.Constant != null) ? setting(rule.Constant, rule.Standard) : rule.Standard;
                bool both = name == "taillight2s" || name == "lindtailside" || name == "rindtailside";
                if (both && colour.X + colour.Y + colour.Z <= 0f)
                {
                    colour = setting("TailLightColor", new Vector4(1f, 0f, 0f, 1f));
                }
                if (colour.X + colour.Y + colour.Z <= 0f)
                {
                    return;         // the car's settings switch it off
                }
                result.Lamp = rule.Lamp;
                result.LampColour = new Vector3(colour.X, colour.Y, colour.Z);
                result.LampBoth = both;
                return;
            }
        }

        // The records of a main .carbin: u32 at 154, then 32 bytes each (docs/FH_vs_FM4_CARBIN.md, section 8).
        public static List<GameLight> Read(byte[] data)
        {
            List<GameLight> lights = new List<GameLight>();
            if (data.Length < 0x158 || Word(data, 0) != 5)
            {
                return lights;
            }
            uint count = Word(data, 0x154);
            for (int i = 0; i < count && count <= 64 && 0x158 + ((i + 1) * 32) <= data.Length; i++)
            {
                int at = 0x158 + (i * 32);
                GameLight light = new GameLight();
                // z grows to the front here, to the rear in the model.
                light.Position = new Vector3(Single(data, at), Single(data, at + 4), -Single(data, at + 8));
                light.Direction = new Vector3(Short(data, at + 12), Short(data, at + 14), -Short(data, at + 16));
                light.Colour = new Vector3(Linear(data[at + 22]), Linear(data[at + 23]), Linear(data[at + 24]));
                // Its unit is not known: as hundredths of a metre, glows of 10 - 38 cm and 1.79 for the beam on the road (kind 4).
                light.Size = data[at + 25] / 100f;
                int kind = data[at + 21];
                light.Lamp = ((kind & 0x10) != 0) ? GameLamp.Reverse : ((kind & 8) != 0) ? GameLamp.Indicator
                    : ((kind & 6) != 0) ? GameLamp.Brake : (light.Direction.Z < 0) ? GameLamp.Head : GameLamp.Tail;
                lights.Add(light);
            }
            return lights;
        }

        private static float Linear(byte value)
        {
            return (float) Math.Pow(value / 255.0, 2.2);
        }

        private static uint Word(byte[] data, int at)
        {
            return (uint) ((data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3]);
        }

        private static float Short(byte[] data, int at)
        {
            return Math.Max(-1f, (short) ((data[at] << 8) | data[at + 1]) / 32767f);
        }

        private static float Single(byte[] data, int at)
        {
            return BitConverter.ToSingle(new byte[] { data[at + 3], data[at + 2], data[at + 1], data[at] }, 0);
        }
    }
}
