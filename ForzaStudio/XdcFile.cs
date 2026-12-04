namespace ForzaStudio
{
    using System;
    using System.IO;
    using System.IO.Compression;

    // .xdc: an .xds texture compressed with deflate (profile thumbnail sheets and the like).
    // Header, big endian: "cxds", version (2), size, compressed size, size again; then raw deflate data.
    public static class XdcFile
    {
        private const int HeaderSize = 20;

        // FM2's profile thumbnails (ForzaProfile\Thumbnails\Thumbnail_N.xdc, 2026-12-04, all 9 of the profile alike): 15 fixed bytes
        // 00000007 00000004 62606830 010C00, compressed size (u32 BE at 15), size (u32 BE at 19), raw deflate from 23. Unpacked it is
        // the car thumbnail file itself (256 x 128 DXT5, 32820 bytes, the same header as an official Thumbnail_<id>.xds).
        private const int Fm2HeaderSize = 23;
        private static readonly byte[] Fm2Magic = { 0x00, 0x00, 0x00, 0x07, 0x00, 0x00, 0x00, 0x04, 0x62, 0x60, 0x68, 0x30, 0x01, 0x0C, 0x00 };

        public static bool IsXdc(byte[] data)
        {
            return (data.Length >= HeaderSize && data[0] == 'c' && data[1] == 'x' && data[2] == 'd' && data[3] == 's') || IsFm2(data);
        }

        public static bool IsFm2(byte[] data)
        {
            if (data.Length < Fm2HeaderSize)
            {
                return false;
            }
            for (int i = 0; i < Fm2Magic.Length; i++)
            {
                if (data[i] != Fm2Magic[i])
                {
                    return false;
                }
            }
            return true;
        }

        public static byte[] Unpack(byte[] data)
        {
            if (!IsXdc(data))
            {
                throw new InvalidDataException("Not an .xdc file (no cxds header).");
            }
            bool fm2 = IsFm2(data);
            int start = fm2 ? Fm2HeaderSize : HeaderSize;
            int size = fm2 ? ReadInt(data, 19) : ReadInt(data, 8);
            byte[] output = new byte[size];
            using (DeflateStream stream = new DeflateStream(new MemoryStream(data, start, data.Length - start), CompressionMode.Decompress))
            {
                int total = 0;
                int read;
                while (total < size && (read = stream.Read(output, total, size - total)) > 0)
                {
                    total += read;
                }
                if (total != size)
                {
                    throw new InvalidDataException(string.Format("The .xdc data is {0} bytes, the header says {1}.", total, size));
                }
            }
            return output;
        }

        // Compresses a texture with the header of the original file (its version is kept).
        public static byte[] Pack(byte[] xds, byte[] original)
        {
            byte[] compressed;
            using (MemoryStream output = new MemoryStream())
            {
                using (DeflateStream stream = new DeflateStream(output, CompressionMode.Compress, true))
                {
                    stream.Write(xds, 0, xds.Length);
                }
                compressed = output.ToArray();
            }
            if (original != null && IsFm2(original))
            {
                byte[] fm2 = new byte[Fm2HeaderSize + compressed.Length];
                Buffer.BlockCopy(Fm2Magic, 0, fm2, 0, Fm2Magic.Length);
                WriteInt(fm2, 15, compressed.Length);
                WriteInt(fm2, 19, xds.Length);
                Buffer.BlockCopy(compressed, 0, fm2, Fm2HeaderSize, compressed.Length);
                return fm2;
            }
            byte[] file = new byte[HeaderSize + compressed.Length];
            Buffer.BlockCopy(original, 0, file, 0, 8);
            WriteInt(file, 8, xds.Length);
            WriteInt(file, 12, compressed.Length);
            WriteInt(file, 16, xds.Length);
            Buffer.BlockCopy(compressed, 0, file, HeaderSize, compressed.Length);
            return file;
        }

        private static int ReadInt(byte[] data, int offset)
        {
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }

        private static void WriteInt(byte[] data, int offset, int value)
        {
            data[offset] = (byte) (value >> 24);
            data[offset + 1] = (byte) (value >> 16);
            data[offset + 2] = (byte) (value >> 8);
            data[offset + 3] = (byte) value;
        }
    }
}
