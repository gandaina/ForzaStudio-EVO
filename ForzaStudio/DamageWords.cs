namespace ForzaStudio
{
    using System;

    // The per-vertex crash damage word of the car models, as the car vertex shaders read it (disassembled
    // 2026-12-10: FM2 default.xex, FM3 shaders_v11.fxobj, FM4 / FH1 / FH2 shaders_v16.fxobj; study and data checks in
    // E:\DEV\fm4dev\DirectPorts\damage\README.md).
    //
    // 32 bits, Xenos format 10_11_11 signed normalised: x = bits 0-10, y = bits 11-21 (both / 1023), z = bits 22-31 (/ 511).
    // The word holds the MOVE of the vertex when its place is fully crushed, in metres, car space:
    //   FM2, FM3, FM4:  move = 2y * (x, +sqrt(1 - x^2 - z^2), z)   (a unit vector with Y >= 0 and a signed half length)
    //   FH1, FH2:       move = 2 * (x, y, z)                         (vsNewDamageFormat)
    // The shaders then add k * move to the position (k = the crush at that place, 0..1: FM3 / FM4 / FH from a grid
    // around the car, FM2 one value per part). FM4 000003FF = x 1, y 0 = no move.
    // On the same car both games hold the same move (FM4 vs FH1 / FH2: same direction on 94-99 % of the vertices, same
    // length), so the words convert exactly: mean error 0.2-1.5 mm. FM2, FM3 and FM4 words are the same encoding.
    // (The conversion removed on 2026-11-10 read the words as plain directions: it gave every vertex a full-length move.)
    internal static class DamageWords
    {
        public const uint MotorsportNone = 0x000003FF;

        public static void Unpack(uint word, out double x, out double y, out double z)
        {
            int ix = (int) (word & 0x7FF);
            int iy = (int) ((word >> 11) & 0x7FF);
            int iz = (int) (word >> 22);
            if (ix >= 1024)
            {
                ix -= 2048;
            }
            if (iy >= 1024)
            {
                iy -= 2048;
            }
            if (iz >= 512)
            {
                iz -= 1024;
            }
            x = Math.Max(-1.0, ix / 1023.0);
            y = Math.Max(-1.0, iy / 1023.0);
            z = Math.Max(-1.0, iz / 511.0);
        }

        public static uint Pack(double x, double y, double z)
        {
            int ix = (int) Math.Round(Clamp(x) * 1023);
            int iy = (int) Math.Round(Clamp(y) * 1023);
            int iz = (int) Math.Round(Clamp(z) * 511);
            return (uint) (ix & 0x7FF) | ((uint) (iy & 0x7FF) << 11) | ((uint) (iz & 0x3FF) << 22);
        }

        // The move of an FM2 / FM3 / FM4 word, metres.
        public static double[] MotorsportMove(uint word)
        {
            double x, y, z;
            Unpack(word, out x, out y, out z);
            double up = Math.Sqrt(Math.Max(0.0, 1.0 - (x * x) - (z * z)));
            return new double[] { 2 * y * x, 2 * y * up, 2 * y * z };
        }

        // The move of an FH1 / FH2 word, metres.
        public static double[] HorizonMove(uint word)
        {
            double x, y, z;
            Unpack(word, out x, out y, out z);
            return new double[] { 2 * x, 2 * y, 2 * z };
        }

        // The FM2 / FM3 / FM4 word of a move: direction turned to Y >= 0, the sign goes into y. Longest move 2 m.
        public static uint MotorsportWord(double[] move)
        {
            double length = Math.Sqrt((move[0] * move[0]) + (move[1] * move[1]) + (move[2] * move[2]));
            if (length < 0.0005)
            {
                return MotorsportNone;
            }
            double sign = (move[1] >= 0) ? 1.0 : -1.0;
            return Pack(sign * move[0] / length, sign * length / 2, sign * move[2] / length);
        }

        // The FH1 / FH2 word of a move.
        public static uint HorizonWord(double[] move)
        {
            return Pack(move[0] / 2, move[1] / 2, move[2] / 2);
        }

        public static uint HorizonToMotorsport(uint word)
        {
            return MotorsportWord(HorizonMove(word));
        }

        public static uint MotorsportToHorizon(uint word)
        {
            return HorizonWord(MotorsportMove(word));
        }

        // Every 4-byte word of a damage table (big-endian), converted in place; tables of another stride (wheel morph
        // tables, 16 bytes) are left alone. Returns the words changed.
        public static int ConvertTable(byte[] data, int stride, bool toMotorsport)
        {
            if (stride != 4 || data == null)
            {
                return 0;
            }
            int changed = 0;
            for (int o = 0; o + 4 <= data.Length; o += 4)
            {
                uint word = (uint) ((data[o] << 24) | (data[o + 1] << 16) | (data[o + 2] << 8) | data[o + 3]);
                uint converted = toMotorsport ? HorizonToMotorsport(word) : MotorsportToHorizon(word);
                if (converted != word)
                {
                    changed++;
                    data[o] = (byte) (converted >> 24);
                    data[o + 1] = (byte) (converted >> 16);
                    data[o + 2] = (byte) (converted >> 8);
                    data[o + 3] = (byte) converted;
                }
            }
            return changed;
        }

        private static double Clamp(double v)
        {
            return Math.Max(-1.0, Math.Min(1.0, v));
        }
    }
}
