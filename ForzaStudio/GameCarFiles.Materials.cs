namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;
    using System.Collections.Generic;

    // What each material of the Game view draws with: the textures of its technique's samplers (Shared.zip\textures.xml) and the
    // game's own numbers, read in the order default.xex names the files (820166F0): Shared.zip\ShaderSettings\Normal.xml,
    // Metallic.xml for a metallic colour, then the car's shadersettings.xml and ColorShaderSettings<colour>.xml. Rims: Normal.xml
    // and the xml of their folder. Tyres: ShaderSettings\Tire\Normal.xml.
    internal partial class GameCarFiles
    {
        // The texture's alpha is the opacity (the pixel shader's last line, every technique read 2026-12-16). The game draws them in
        // the opaque pass with the alpha test; grille1 / grille2 without _alpha are solid.
        internal static readonly HashSet<string> Cutouts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "badge", "badge2", "brake_badge", "emblem", "wheel_emblem", "stripe_badge", "liverybadge", "cockpit_badge", "white_brake",
            "bumper_frame", "defrost_lines", "grille1_alpha", "grille2_alpha", "cockpit_grille1_alpha", "cockpit_grille2_alpha",
        };

        // Technique -> constant -> value, of one or more files laid over each other.
        internal sealed class Numbers
        {
            internal readonly Dictionary<string, Dictionary<string, float[]>> entries = new Dictionary<string, Dictionary<string, float[]>>(StringComparer.OrdinalIgnoreCase);

            private Dictionary<string, Dictionary<string, float[]>> first;        // of the first file laid: the game's own numbers

            public void Lay(ShaderSettings file)
            {
                if (file == null)
                {
                    return;
                }
                foreach (ShaderSettings.Entry entry in file.Entries)
                {
                    Dictionary<string, float[]> values = ArchiveEditorForm.ShaderValues(file, entry.Name);
                    Dictionary<string, float[]> before;
                    if (values == null)
                    {
                        continue;
                    }
                    if (!this.entries.TryGetValue(entry.Name, out before))
                    {
                        this.entries[entry.Name] = before = new Dictionary<string, float[]>(StringComparer.Ordinal);
                    }
                    foreach (KeyValuePair<string, float[]> value in values)
                    {
                        before[value.Key] = value.Value;
                    }
                }
                if (this.first == null)
                {
                    this.first = new Dictionary<string, Dictionary<string, float[]>>(StringComparer.OrdinalIgnoreCase);
                    foreach (KeyValuePair<string, Dictionary<string, float[]>> entry in this.entries)
                    {
                        this.first[entry.Key] = new Dictionary<string, float[]>(entry.Value, StringComparer.Ordinal);
                    }
                }
            }

            public Values Of(string technique, ICollection<string> constants)
            {
                Values values = new Values();
                values.Constants = constants;
                this.entries.TryGetValue(technique, out values.Set);
                if (this.first != null)
                {
                    this.first.TryGetValue(technique, out values.Own);
                }
                return values;
            }
        }

        // The constants one technique reads, with their values.
        internal sealed class Values
        {
            public ICollection<string> Constants;       // null: not known
            public Dictionary<string, float[]> Set;
            public Dictionary<string, float[]> Own;     // the game's own numbers, before the car's

            public float Standard(string name)
            {
                float[] value;
                return (this.Own != null && this.Own.TryGetValue(name, out value) && value.Length > 0) ? value[0] : 0f;
            }

            // How many times the game's own the car's numbers are, together. 1 when the game gives none.
            public float Ratio(params string[] names)
            {
                float now = 0f, own = 0f;
                foreach (string name in names)
                {
                    now += this.Get(name, 0f);
                    own += (this.Constants == null || this.Has(name)) ? this.Standard(name) : 0f;
                }
                return (own > 0f) ? now / own : 1f;
            }

            public bool Has(string name)
            {
                return this.Constants != null && this.Constants.Contains(name);
            }

            public float Get(string name, float standard)
            {
                float[] value;
                return (this.Set != null && (this.Constants == null || this.Has(name)) && this.Set.TryGetValue(name, out value) && value.Length > 0) ? value[0] : standard;
            }

            public Vector4 Tone(string name, Vector4 standard)
            {
                float[] value;
                if (this.Set == null || (this.Constants != null && !this.Has(name)) || !this.Set.TryGetValue(name, out value) || value.Length < 3)
                {
                    return standard;
                }
                return new Vector4(value[0], value[1], value[2], (value.Length > 3) ? value[3] : 1f);
            }
        }

        internal readonly Dictionary<string, ShaderSettings> settingFiles = new Dictionary<string, ShaderSettings>(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, Numbers> rimNumbers = new Dictionary<string, Numbers>(StringComparer.OrdinalIgnoreCase);
        internal Numbers carNumbers;
        internal int colour;
        internal bool metallic;

        // The colour shown: its number in Combo_Colors and its Metallic flag. True: the paint has other numbers than before.
        internal virtual bool SetColour(int sequence, bool isMetallic)
        {
            bool changed = isMetallic != this.metallic || (sequence != this.colour && (this.ColourFile(sequence) != null || this.ColourFile(this.colour) != null));
            this.colour = sequence;
            this.metallic = isMetallic;
            if (changed)
            {
                this.carNumbers = null;
            }
            return changed;
        }

        internal virtual ShaderSettings ColourFile(int sequence)
        {
            return (sequence > 0) ? this.SettingsFile(this.Car, "colorshadersettings" + sequence + ".xml") : null;
        }

        internal virtual ShaderSettings SettingsFile(Place place, string file)
        {
            if (place == null)
            {
                return null;
            }
            place = place.Of(file);
            string key = place.Archive.FilePath + "|" + place.Folder + file;
            ShaderSettings settings;
            if (!this.settingFiles.TryGetValue(key, out settings))
            {
                ForzaZip.Entry entry = place.Find(file);
                try
                {
                    settings = (entry != null) ? ShaderSettings.Parse(place.Archive.Read(entry)) : null;
                }
                catch (Exception)
                {
                    settings = null;
                }
                this.settingFiles[key] = settings;
            }
            return settings;
        }

        // The game's own numbers: Normal.xml, Metallic.xml.
        internal virtual ShaderSettings GameSettings(string file)
        {
            return this.SettingsFile(this.Shared(), "ShaderSettings/" + file);
        }

        internal virtual Numbers CarNumbers()
        {
            if (this.carNumbers == null)
            {
                this.carNumbers = new Numbers();
                this.carNumbers.Lay(this.GameSettings("Normal.xml"));
                if (this.metallic)
                {
                    this.carNumbers.Lay(this.GameSettings("Metallic.xml"));
                }
                this.carNumbers.Lay(this.SettingsFile(this.Car, "shadersettings.xml"));
                this.carNumbers.Lay(this.ColourFile(this.colour));
            }
            return this.carNumbers;
        }

        internal virtual void ForgetSettings()
        {
            this.settingFiles.Clear();
            this.rimNumbers.Clear();
            this.carNumbers = null;
        }

        // A part of the car: body, kits, brakes, cockpit.
        internal virtual GameMaterial Material(string material, ShaderTextures.Kind kind)
        {
            return this.Material(material, kind, null);
        }

        // caliperTint: the car's CaliperRGBFront / Rear, for the material "caliper" alone.
        internal virtual GameMaterial Material(string material, ShaderTextures.Kind kind, System.Drawing.Color? caliperTint)
        {
            ShaderTextures table = ShaderTextures.ForRace(this.GameRoot);
            string name = (material ?? "").ToLowerInvariant();
            string technique = (table.Problem == null) ? table.TechniqueOf(name, kind) ?? name : name;
            GameMaterial result = Look(name, technique.ToLowerInvariant(), this.CarNumbers().Of(technique, (table.Problem == null) ? table.ConstantsOf(technique) : null));
            if (kind == ShaderTextures.Kind.Cockpit && result.Painted && result.OwnPaint == null)
            {
                // The hood is often in the cockpit file only, with cockpit_body: no PaintScale and no flakes, twice as light beside the
                // body in a metallic colour (user 2026-12-16, 370Z grey). The car has one paint: the body's numbers.
                GameMaterial body = this.Material("body", ShaderTextures.Kind.Lod0, null);
                if (body.Painted && body.OwnPaint == null)
                {
                    result = body;
                }
            }
            result.Colour = this.CarTexture(material, kind);
            if (table.Problem == null && table.TechniqueOf(name, kind) == null)
            {
                result.PlainColour = true;      // the game's `missing` technique: black
                result.Tint = new Vector3(0.004f);
            }
            if (caliperTint.HasValue && name.StartsWith("caliper", StringComparison.Ordinal))
            {
                result.Tinted = true;
                result.Second = new Vector3(caliperTint.Value.R / 255f, caliperTint.Value.G / 255f, caliperTint.Value.B / 255f);
            }
            if (table.Problem == null)
            {
                foreach (ShaderTextures.Texture texture in table.AllTextures(name, kind))
                {
                    bool normal = (texture.Sampler.IndexOf("Normal", StringComparison.OrdinalIgnoreCase) >= 0 && !IsShowroom(texture.File))
                        || string.Equals(texture.Sampler, "CarbonFiberSampler", StringComparison.OrdinalIgnoreCase) || (result.Mottle && texture.Sampler == "CloudsSampler");
                    if (normal && result.Normal == null)
                    {
                        result.Normal = this.Find(texture);
                    }
                }
            }
            // Leather, plastic and stitching repeat on the second UVs; grilles and carbon on the first, with their colour.
            result.NormalSecondUv = result.Mottle || technique.StartsWith("cockpit_bump", StringComparison.OrdinalIgnoreCase);
            if (technique.IndexOf("stitching", StringComparison.OrdinalIgnoreCase) >= 0 && result.Normal != null)
            {
                result.Blended = result.Cutout = result.AlphaFromNormal = true;
            }
            Solid(result);
            this.SetLamp(result, name, technique, kind);
            return result;
        }

        // Which lamps light up. FM4: tail_light and its variants with the brakes (BrakeColor, 2 0 0 in Normal.xml, times the lamp's
        // picture and brakeReverseAmount), reverse_light in reverse gear; its headlights never light up.
        internal virtual void SetLamp(GameMaterial result, string material, string technique, ShaderTextures.Kind kind)
        {
            string name = technique.ToLowerInvariant();
            bool brake = name.StartsWith("tail_light", StringComparison.Ordinal);
            if (!brake && !name.StartsWith("reverse_light", StringComparison.Ordinal))
            {
                return;
            }
            ShaderTextures table = ShaderTextures.ForRace(this.GameRoot);
            Values v = this.CarNumbers().Of(technique, (table.Problem == null) ? table.ConstantsOf(technique) : null);
            result.Lamp = brake ? GameLamp.Brake : GameLamp.Reverse;
            result.LampColour = brake ? Three(v.Tone("BrakeColor", new Vector4(2f, 0f, 0f, 0f))) : Three(v.Tone("ReverseLightColor", Vector4.One));
        }

        // The car's light records; FM4 has none.
        internal virtual List<GameLight> Lights()
        {
            return new List<GameLight>();
        }

        // A mesh that only holds the place of a part the model does not have: not drawn.
        internal virtual bool IsPlaceholder(string part, string material, int vertices)
        {
            return false;
        }

        // Media\wheels: the tyre model of a letter.
        internal virtual string TireName(char letter)
        {
            return "Tire" + char.ToUpperInvariant(letter);
        }

        // No picture to take the opacity from: solid.
        internal static void Solid(GameMaterial material)
        {
            if (material.AlphaIsOpacity && material.Colour == null)
            {
                material.AlphaIsOpacity = false;
                if (material.Cutout)
                {
                    material.Blended = material.Cutout = false;
                }
            }
        }

        internal virtual GamePicture Find(ShaderTextures.Texture texture)
        {
            GamePicture bitmap = (texture.Where == ShaderTextures.Place.Shared) ? this.Picture(this.Shared(), texture.File) : null;
            return bitmap ?? ((texture.Where != ShaderTextures.Place.Wheel) ? this.Picture(this.Car, texture.File) : null);
        }

        // Rims: wheel_LOD0.xds on LOD 0, wheel.xds on LODs 1-5 (828FBB38). The tyre that LODs 1-5 carry: Shared.zip tire<A|B|C>0.xds (828FE2E8).
        // How fast the wheels turn, 0 = still to 3: wheel0.xds ... wheel3.xds on the rim's blur meshes, tire<letter>0 ... 3 on LOD 1-5's tyres.
        internal int WheelSpeed;

        // blur_rim: the rim drawn flat, its alpha the gaps between the spokes, more and more smeared. blur_lip has the still picture.
        internal GameMaterial BlurMaterial(Place rim, string rimName, string material, int lod, char tire)
        {
            string name = (material ?? "").ToLowerInvariant();
            if (name.IndexOf("lip", StringComparison.Ordinal) >= 0)
            {
                return this.RimMaterial(rim, rimName, (name.IndexOf("chrome", StringComparison.Ordinal) >= 0) ? "chrome_rim" : "rim", lod, tire);
            }
            GameMaterial result = new GameMaterial();
            for (int speed = this.WheelSpeed; speed >= 0 && result.Colour == null; speed--)
            {
                result.Colour = this.Picture(rim, "wheel" + speed + ".xds");
            }
            result.Colour = result.Colour ?? this.Picture(rim, "wheel.xds");
            result.Rough = 0.45f;
            bool chrome = name.IndexOf("chrome", StringComparison.Ordinal) >= 0;
            result.Metal = chrome ? 0.95f : 0.5f;
            result.Tint = new Vector3(chrome ? 2.5f : 1.2f);
            if (result.Colour != null)
            {
                result.Blended = result.AlphaIsOpacity = true;
                result.Cutout = this.WheelSpeed == 0;
                result.Opacity = 0f;
                result.MaxOpacity = 1f;
                result.Coat = 0f;
            }
            return result;
        }

        internal GamePicture TirePicture(char tire)
        {
            return ((this.WheelSpeed > 0) ? this.Picture(this.Shared(), "tire" + tire + this.WheelSpeed + ".xds") : null) ?? this.Picture(this.Shared(), "tire" + tire + "0.xds");
        }

        internal virtual GameMaterial RimMaterial(Place rim, string rimName, string material, int lod, char tire)
        {
            string name = (material ?? "").ToLowerInvariant();
            if (GameWheelModel.IsTire(name))
            {
                GameMaterial rubber = this.Rubber();
                rubber.Colour = this.TirePicture(tire);
                return rubber;
            }
            Numbers numbers;
            if (!this.rimNumbers.TryGetValue(rimName, out numbers))
            {
                numbers = new Numbers();
                numbers.Lay(this.GameSettings("Normal.xml"));
                numbers.Lay(this.SettingsFile(rim, rimName + ".xml"));
                this.rimNumbers[rimName] = numbers;
            }
            GameMaterial result = Look(name, name, numbers.Of(name, ShaderTextures.ForRace(this.GameRoot).ConstantsOf(name)));
            if (name == "rim" || name == "inner_rim" || name == "outer_rim" || name == "wheel_emblem")
            {
                result.Colour = ((lod == 0) ? this.Picture(rim, "wheel_LOD0.xds") : null) ?? this.Picture(rim, "wheel.xds");
            }
            if (name == "rim" || name == "inner_rim" || name == "outer_rim")
            {
                // Painted alloy: the picture's colour with metal in it, under a thin lacquer.
                result.Metal = 0.75f;
                result.Rough = 0.38f;
                result.Coat = 0.5f;
                result.CoatBase = 0.04f;
                result.Mirrored = 1f;
            }
            Solid(result);
            return result;
        }

        // The LOD 0 tyre: its own sidewall<x>_CLR / _NRM.xds and tread<x>_CLR / _NRM.xds (82600C08).
        internal virtual GameMaterial TireMaterial(Place tire, string material, char letter)
        {
            string part = (material ?? "").ToLowerInvariant().StartsWith("tread") ? "tread" : "sidewall";
            GameMaterial rubber = this.Rubber();
            rubber.Colour = this.Picture(tire, part + letter + "_CLR.xds");
            rubber.Normal = this.Picture(tire, part + letter + "_NRM.xds");
            return rubber;
        }

        // SpecularAmount 50-80 and SpecularPower 5 in Tire\Normal.xml: a wide, dull shine that brings the relief out.
        internal virtual GameMaterial Rubber()
        {
            GameMaterial rubber = new GameMaterial();
            // User 2026-12-16: "le gomme sono molto shiny", then "le gomme non hanno normal map": dull, but the relief needs a wide
            // soft shine and rubber that is not black (the pictures hold 0.7 % of the light, rubber sends back 3 - 4 %).
            rubber.Rough = 0.66f;
            rubber.Shine = 0.036f;
            rubber.Tint = new Vector3(4f);
            rubber.Bump = 1.35f;
            return rubber;
        }

        internal static float Mirrors(float index)
        {
            float f = (index - 1f) / (index + 1f);
            return MathHelper.Clamp(f * f, 0f, 0.6f);
        }

        // The game's numbers into this renderer's material.
        internal virtual GameMaterial Look(string material, string technique, Values v)
        {
            GameMaterial m = new GameMaterial();
            ShaderKind kind = ShaderLook.For(technique);
            if (v.Has("FresnelIndex") || (v.Constants == null && kind == ShaderKind.Paint))
            {
                m.Coat = MathHelper.Clamp(v.Get("FresnelScalar", 1f), 0f, 1f);
                m.CoatBase = Mirrors(v.Get("FresnelIndex", 1.65f));
            }
            m.Mirrored = MathHelper.Clamp(v.Get("CubeScale", 1f), 0.3f, 1.5f);
            float scale = 1f;
            foreach (string key in new string[] { "PaintScale", "CockpitPaintScale", "CockpitPlasticPaintScale", "CockpitMetalPaintScale", "PristinePaintScale" })
            {
                scale *= MathHelper.Clamp(v.Get(key, 1f), 0.02f, 4f);
            }
            m.Tint = new Vector3(scale);
            // The highlight: its width from the power, its strength from amount x colour.
            bool cockpit = v.Has("CockpitSpecularPower2");
            float power = v.Get("SpecularPower", 20f), amount;
            if (cockpit)
            {
                // Two highlights: the game's own numbers use the second alone, cars set the first too.
                float one = v.Get("CockpitSpecularAmount", 0f), two = v.Get("CockpitSpecularAmount2", 0f);
                amount = one + two;
                power = (one > two) ? v.Get("CockpitSpecularPower", 5f) : v.Get("CockpitSpecularPower2", 5f);
            }
            else
            {
                amount = v.Get("SpecularAmount", 0f) * Vector3.Dot(Three(v.Tone("SpecularColor", Vector4.One)), new Vector3(0.3f, 0.6f, 0.1f));
            }
            m.Rough = MathHelper.Clamp((float) Math.Pow(2.0 / (Math.Max(1f, power) + 2.0), 0.25), 0.42f, 0.92f);
            m.Shine = MathHelper.Clamp(0.02f + (0.03f * amount), 0.02f, 0.06f);
            // CockpitNormalScale repeats the normal map, CockpitBumpScale is the strength of the relief, CockpitBumpBias its mip bias
            // (cockpit_bump_*'s pixel shader); carbon and grilles repeat on the first UVs (their vertex shaders).
            m.Bump = v.Get("CockpitBumpScale", 1f);
            m.NormalScale = v.Get("CockpitNormalScale", 1f) * v.Get("CarbonFiberScale", 1f) * v.Get("MottleTile", 1f);
            m.NormalBias = v.Get("CockpitBumpBias", 0f) + v.Get("CarbonFiberMipBias", 0f);
            m.UvScale = v.Get("CarbonFiberScale", 1f) * v.Get("GrilleScale", 1f);
            if (Cutouts.Contains(technique))
            {
                m.Blended = m.Cutout = m.AlphaIsOpacity = true;
                m.Tint *= Three(v.Tone("GrilleColor", Vector4.One));
                return m;
            }
            if (CarbinModel.IsTransparentPassMaterial(material) || technique == "cockpit_glass")
            {
                if (technique.StartsWith("detail_glass", StringComparison.Ordinal))
                {
                    // The shader gives the lamp's picture + GlassColor with alpha 1: a filter over what is behind (white = clear).
                    m.Blended = m.Filter = true;
                    m.Tint = Three(v.Tone("GlassColor", new Vector4(0f, 0.07f, 0.06f, 0.1f)));
                    m.Light = v.Get("LightValues", 1f);
                    m.Dark = v.Get("DarkValues", v.Has("DarkValues") ? 0f : m.Light);
                    m.Coat = 1f;
                    m.CoatBase = 0.05f;
                    m.Mirrored = 1f;
                    return m;
                }
                Vector4 glass = v.Tone("GlassColor", new Vector4(0f, 0.07f, 0.06f, 0.1f));
                m.Blended = true;
                m.Tint = Three(glass) * scale;
                m.Opacity = MathHelper.Clamp(glass.W, 0f, 1f);
                m.MaxOpacity = v.Get("GlassMaxOpacity", 1f);
                m.Rough = 0.2f;
                if (technique == "lights_glass")
                {
                    m.AlphaIsOpacity = true;        // the larger of the picture's alpha and the colour's
                }
                else
                {
                    m.PlainColour = true;           // DamageGlassSampler is the broken glass
                }
                if (technique == "cockpit_glass")
                {
                    // GlassMaxOpacity 0: the game draws nothing but the dirt; a trace of the reflection says it is there.
                    m.MaxOpacity = 1f;
                    m.Coat = 0.25f;
                    m.Opacity = 0f;
                }
                return m;
            }
            switch (kind)
            {
                case ShaderKind.Paint:
                    m.Painted = true;
                    m.Rough = 0.55f;
                    Tones(m, v);
                    m.Flakes = new Vector4(v.Get("SpecularAmount2", 0f), Math.Max(1f, v.Get("SpecularPower2", 4f)), v.Get("SpecularAmount3", 0f), Math.Max(1f, v.Get("SpecularPower3", 2f)));
                    break;
                case ShaderKind.Chrome:
                    m.PlainColour = true;
                    m.Tint = new Vector3(0.78f);
                    m.Metal = 1f - (0.6f * MathHelper.Clamp(v.Get("ChromeDiffuseScale", 0f) - v.Standard("ChromeDiffuseScale"), 0f, 1f));
                    m.Rough = (technique.IndexOf("mirror", StringComparison.Ordinal) >= 0) ? 0.02f : 0.07f;
                    break;
                case ShaderKind.GlossBlack:
                    m.PlainColour = true;
                    m.Tint = new Vector3(0.004f);
                    m.Coat = Math.Max(m.Coat, 0.1f);
                    break;
                case ShaderKind.Metal:
                    if (technique.IndexOf("metal", StringComparison.Ordinal) >= 0)
                    {
                        m.Tint = new Vector3(0.6f);     // the game's is the static cube alone (PaintScale 0.002)
                        m.Metal = 0.9f;
                        m.Rough = 0.36f;
                    }
                    break;
                case ShaderKind.Carbon:
                    m.Tint = Three(v.Tone("CarbonFiberDiffuseColor", new Vector4(0.05f, 0.05f, 0.05f, 0f)));
                    m.Second = Three(v.Tone("CarbonFiberDiffuseColor2", new Vector4(m.Tint, 0f)));
                    m.Tint *= 0.42f;        // the lacquer adds to it
                    m.Second *= 0.42f;
                    m.Weave = true;
                    m.Shine = MathHelper.Clamp(0.12f * v.Tone("CarbonFiberSpecularColor2", new Vector4(0.25f)).X, 0.01f, 0.2f);
                    m.Rough = MathHelper.Clamp((float) Math.Pow(2.0 / (v.Get("CarbonFiberSpecularPower2", 12f) + 2.0), 0.25), 0.3f, 0.9f);
                    break;
                case ShaderKind.Light:
                    m.Glow = 0.12f;
                    m.Metal = (technique.IndexOf("reflector", StringComparison.Ordinal) >= 0) ? 0.7f : 0f;
                    m.Tint = new Vector3(Math.Min(1f, scale * ((m.Metal > 0) ? 1.6f : 1.2f)));
                    m.Rough = 0.3f;
                    break;
                case ShaderKind.Emissive:
                    if (technique.IndexOf("digital_gauge", StringComparison.Ordinal) >= 0)
                    {
                        m.PlainColour = true;       // the game draws the dash page on it: a screen that is off
                        m.Tint = new Vector3(0.006f);
                        break;
                    }
                    m.Glow = 0.45f * MathHelper.Clamp(v.Ratio("GaugeEmissiveScale", "GaugeAmbientAmt"), 0f, 4f);       // 1 with the game's own numbers
                    break;
            }
            // Materials without a picture of their own: a flat colour.
            if (v.Has("DiffuseColor"))
            {
                m.Tint *= Three(v.Tone("DiffuseColor", Vector4.One));
            }
            if (v.Has("StitchColor"))
            {
                m.Tint *= Three(v.Tone("StitchColor", Vector4.One));
            }
            if (v.Has("MottleLight"))
            {
                m.Mottle = true;
                m.Light = v.Get("MottleLight", 0.52f);
                m.Dark = v.Get("MottleDark", 0.05f);
                m.Tint = Three(v.Tone("DiffuseColorMultiply", Vector4.One));
                m.Rough = 0.85f;
            }
            if (v.Has("CockpitHeadlinerColor"))
            {
                m.PlainColour = true;
                m.Tint *= Three(v.Tone("CockpitHeadlinerColor", Vector4.One));
            }
            if (v.Has("BlackColor"))
            {
                m.PlainColour = true;
                m.Tint = new Vector3(0.01f);
                m.Rough = 0.85f;
            }
            if (kind != ShaderKind.Paint && v.Has("PaintColor") && v.Has("TwoToneColor"))
            {
                // The body's shader with a paint of its own (weatherstrip, cage, race_kit_red...): the texture's alpha is the mask here too.
                m.Painted = true;
                m.OwnPaint = Three(v.Tone("PaintColor", new Vector4(0f, 0f, 0f, 1f)));
                Tones(m, v);
            }
            return m;
        }

        internal static void Tones(GameMaterial m, Values v)
        {
            Vector4 two = v.Tone("TwoToneColor", Vector4.Zero), metal = v.Tone("MetalColor", Vector4.Zero);
            m.TwoTone = new Vector4(two.X, two.Y, two.Z, v.Get("TwoToneScale", 0f));
            m.MetalTone = new Vector4(metal.X, metal.Y, metal.Z, v.Get("MetalScale", 0f));
            m.ToneShape = new Vector4(Math.Max(0.1f, v.Get("TwoTonePower", 5f)), v.Get("TwoToneBias", 0f), Math.Max(0.1f, v.Get("MetalPower", 5f)), v.Get("MetalBias", 0f));
        }

        internal static Vector3 Three(Vector4 value)
        {
            return new Vector3(value.X, value.Y, value.Z);
        }
    }
}
