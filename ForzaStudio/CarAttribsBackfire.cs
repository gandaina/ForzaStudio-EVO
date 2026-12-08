using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ForzaStudio
{
    // The backfire flame direction of a car: carattribs.xml (inside the car zip), element <General Version="3" ...>.
    // Found in default.xex 2026-12-04 (sub_82903B80, the CarAttributes reader): from version 3 it reads
    // OverrideBackireDirection (0/1), BackirePitch and BackfireYaw (radians); the typos are the game's own names.
    // Version 2 adds SLODDropShadowScale (2.0 on every FM4 car that has it). One direction for the whole car, every
    // exhaust emitter of the carbin uses it. Without the override every flame goes to the rear (+Z).
    // In game (DEV Supra, 2026-12-04): yaw +90 deg turns the flame from the rear to the car's right (+X; the steering
    // wheel of left-hand-drive cars is at -X). Six FM4 cars use it (R15 TDI, B09, D-Type, Firebird 69/77, ARX-01b).
    public static class CarAttribsBackfire
    {
        public const string EntryName = "carattribs.xml";

        private static readonly Regex General = new Regex(@"<General\b[^>]*?/?>", RegexOptions.IgnoreCase);

        public static bool IsEntry(string name)
        {
            return name != null && name.EndsWith(EntryName, StringComparison.OrdinalIgnoreCase);
        }

        // The direction in the file (radians). False when the override is off or missing (flames to the rear).
        public static bool Read(string xml, out float pitch, out float yaw)
        {
            pitch = 0f;
            yaw = 0f;
            Match general = (xml == null) ? Match.Empty : General.Match(xml);
            if (!general.Success)
            {
                return false;
            }
            string tag = general.Value;
            pitch = Number(Attribute(tag, "BackirePitch"));
            yaw = Number(Attribute(tag, "BackfireYaw"));
            return Version(tag) >= 3 && Number(Attribute(tag, "OverrideBackireDirection")) != 0f;
        }

        // xml with the direction written (radians). Override off: the attributes stay but the override becomes 0; a file
        // that never had them is returned unchanged. Override on: <General> gets Version="3" (SLODDropShadowScale="2.000000"
        // added when missing, like every FM4 version 3 file) and the three attributes; a file without <General> gets one.
        public static string Write(string xml, bool on, float pitch, float yaw)
        {
            Match general = General.Match(xml);
            if (!general.Success)
            {
                if (!on)
                {
                    return xml;
                }
                int end = xml.LastIndexOf("</CarAttributes>", StringComparison.OrdinalIgnoreCase);
                if (end < 0)
                {
                    throw new InvalidOperationException("carattribs.xml has no <CarAttributes> element.");
                }
                string line = "  <General Version=\"3\" OpenCockpit=\"0\" SLODDropShadowScale=\"2.000000\" OverrideBackireDirection=\"1\" BackirePitch=\""
                    + Text(pitch) + "\" BackfireYaw=\"" + Text(yaw) + "\"/>" + NewLine(xml);
                return xml.Substring(0, end) + line + xml.Substring(end);
            }
            string tag = general.Value;
            if (!on && Attribute(tag, "OverrideBackireDirection") == null)
            {
                return xml;
            }
            if (on)
            {
                if (Version(tag) < 3)
                {
                    tag = SetAttribute(tag, "Version", "3", true);
                }
                if (Attribute(tag, "SLODDropShadowScale") == null)
                {
                    tag = SetAttribute(tag, "SLODDropShadowScale", "2.000000", false);
                }
                tag = SetAttribute(tag, "OverrideBackireDirection", "1", false);
                tag = SetAttribute(tag, "BackirePitch", Text(pitch), false);
                tag = SetAttribute(tag, "BackfireYaw", Text(yaw), false);
            }
            else
            {
                tag = SetAttribute(tag, "OverrideBackireDirection", "0", false);
            }
            return xml.Substring(0, general.Index) + tag + xml.Substring(general.Index + general.Length);
        }

        // The flame direction in model axes (Z to the rear, X to the car's right, Y up) for the view's arrow.
        // Yaw turns +Z towards +X (checked in game). Positive pitch = up (checked in game: DEV Supra pitch +45 deg, 2026-12-08).
        public static float[] Direction(bool on, float pitch, float yaw)
        {
            if (!on)
            {
                return new float[] { 0f, 0f, 1f };
            }
            double c = Math.Cos(pitch);
            return new float[] { (float) (Math.Sin(yaw) * c), (float) Math.Sin(pitch), (float) (Math.Cos(yaw) * c) };
        }

        // The zip's carattribs.xml as text (BOM dropped) or null.
        public static string Decode(byte[] data)
        {
            if (data == null)
            {
                return null;
            }
            int skip = (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) ? 3 : 0;
            return Encoding.UTF8.GetString(data, skip, data.Length - skip);
        }

        // text back to bytes, with the BOM when the original had one.
        public static byte[] Encode(string text, byte[] original)
        {
            byte[] body = Encoding.UTF8.GetBytes(text);
            bool bom = original != null && original.Length >= 3 && original[0] == 0xEF && original[1] == 0xBB && original[2] == 0xBF;
            if (!bom)
            {
                return body;
            }
            byte[] data = new byte[body.Length + 3];
            data[0] = 0xEF;
            data[1] = 0xBB;
            data[2] = 0xBF;
            Buffer.BlockCopy(body, 0, data, 3, body.Length);
            return data;
        }

        private static int Version(string tag)
        {
            return (int) Number(Attribute(tag, "Version"));
        }

        private static string Attribute(string tag, string name)
        {
            Match match = Regex.Match(tag, @"\s" + name + "=\"([^\"]*)\"");
            return match.Success ? match.Groups[1].Value : null;
        }

        // Replaces the attribute's value, or adds it: right after "<General" when first, else before the tag's end.
        private static string SetAttribute(string tag, string name, string value, bool first)
        {
            Regex existing = new Regex(@"(\s" + name + "=\")[^\"]*(\")");
            if (existing.IsMatch(tag))
            {
                return existing.Replace(tag, "${1}" + value + "${2}", 1);
            }
            string attribute = " " + name + "=\"" + value + "\"";
            if (first)
            {
                return tag.Insert("<General".Length, attribute);
            }
            int end = tag.EndsWith("/>") ? tag.Length - 2 : tag.Length - 1;
            while (end > 0 && char.IsWhiteSpace(tag[end - 1]))
            {
                end--;
            }
            return tag.Insert(end, attribute);
        }

        private static float Number(string text)
        {
            float value;
            return (text != null && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) ? value : 0f;
        }

        private static string Text(float value)
        {
            return value.ToString("0.000000", CultureInfo.InvariantCulture);
        }

        private static string NewLine(string xml)
        {
            return xml.Contains("\r\n") ? "\r\n" : "\n";
        }
    }
}
