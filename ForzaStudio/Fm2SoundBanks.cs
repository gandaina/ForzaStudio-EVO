namespace ForzaStudio
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // FM2 engine banks for the newer games (fm2sound study 2026-12-12, E:\DEV\fm4dev\DirectPorts\fm2sound\README.md):
    //  - FM2: FSB3 v3.1 (version 0x00030001, header flags 0), one mono XMA1 stream per sample (mode 0x01100020 = XMA | ENABLEFX |
    //    MONO), 2048-byte packets, record = 80 bytes + XMA1 seek table (one entry per packet). FM3 ships 160 engine banks in
    //    exactly this form (Soundbanks\LOD1) next to 174 FSB4, so FM3 reads an FM2 bank as it is.
    //  - FM4 / FH1 / FH2 ship FSB4 only (version 0x00040000, flags 0x40, mode 0x01000000) with XMA2 packets. Their FMOD still
    //    has the "FSB3" magic (xex strings FSB2/FSB3/FSB4 in fm3, fm4, fh1), so FSB3 may load there too: in-game test.
    //  - XMA1 -> XMA2 is a packet header change only (same frames): XMA1 = 4-bit sequence + 2 bits, XMA2 = 6-bit count of
    //    the frames that start in the packet; the 15-bit first-frame bit offset, 3 bits and 8-bit packet skip are the same.
    //    FSB4's record: 80 bytes, +72 = record size (FM4 / FH; FM3 writes 0), then 3 zero dwords, the byte size of the seek
    //    data, 1, entries + 1, the entries = decoded samples (frames x 512) at the start of every 32 KB block + the total.
    internal static class Fm2SoundBanks
    {
        public const int PacketSize = 2048;
        public const int BlockSize = 0x8000;

        public sealed class Sample
        {
            public string Name;
            public byte[] Record;       // the whole source record (FSB3: 80 bytes + seek table)
            public byte[] Data;
            public int Length { get { return BitConverter.ToInt32(this.Record, 32); } }
            public int Rate { get { return BitConverter.ToInt32(this.Record, 52); } }
            public int Channels { get { return BitConverter.ToUInt16(this.Record, 62); } }
            public uint Mode { get { return BitConverter.ToUInt32(this.Record, 48); } }
        }

        public static List<Sample> ReadFsb3(byte[] d)
        {
            if (d.Length < 24 || Encoding.ASCII.GetString(d, 0, 4) != "FSB3")
            {
                throw new InvalidDataException("not an FSB3 bank");
            }
            int n = BitConverter.ToInt32(d, 4), records = BitConverter.ToInt32(d, 8), data = BitConverter.ToInt32(d, 12);
            uint flags = BitConverter.ToUInt32(d, 20);
            if ((flags & 2) != 0)
            {
                throw new InvalidDataException("FSB3 with basic headers (flag 2): not an FM2 engine bank");
            }
            List<Sample> list = new List<Sample>();
            int p = 24, off = 24 + records;
            for (int i = 0; i < n; i++)
            {
                int size = BitConverter.ToUInt16(d, p);
                Sample s = new Sample();
                s.Record = new byte[size];
                Buffer.BlockCopy(d, p, s.Record, 0, size);
                s.Name = Encoding.ASCII.GetString(d, p + 2, 30).TrimEnd('\0');
                int comp = BitConverter.ToInt32(d, p + 36);
                s.Data = new byte[comp];
                Buffer.BlockCopy(d, off, s.Data, 0, comp);
                off += comp;
                p += size;
                list.Add(s);
            }
            if (off != 24 + records + data)
            {
                throw new InvalidDataException("FSB3 sample sizes do not add up to the data size");
            }
            return list;
        }

        // FSB3 v3.1 with the given samples, records and data copied byte for byte (FM2 = FM3 form).
        public static byte[] WriteFsb3(IList<Sample> samples)
        {
            int records = 0, data = 0;
            foreach (Sample s in samples)
            {
                records += s.Record.Length;
                data += s.Data.Length;
            }
            MemoryStream m = new MemoryStream();
            BinaryWriter w = new BinaryWriter(m);
            w.Write(Encoding.ASCII.GetBytes("FSB3"));
            w.Write(samples.Count);
            w.Write(records);
            w.Write(data);
            w.Write(0x00030001);
            w.Write(0);
            foreach (Sample s in samples)
            {
                w.Write(s.Record);
            }
            foreach (Sample s in samples)
            {
                w.Write(s.Data);
            }
            return m.ToArray();
        }

        // ---- XMA packets ----

        private static uint Header(byte[] d, int packet)
        {
            int o = packet * PacketSize;
            return ((uint) d[o] << 24) | ((uint) d[o + 1] << 16) | ((uint) d[o + 2] << 8) | d[o + 3];
        }

        private static int Bit(byte[] d, long bit)
        {
            return (d[bit >> 3] >> (7 - (int) (bit & 7))) & 1;
        }

        // Frames that START in every packet (walking the 15-bit frame lengths across packets). Works on XMA1 and XMA2
        // (the first-frame offset and the frame layout are the same). Throws when the stream does not parse.
        public static int[] FramesPerPacket(byte[] d)
        {
            if (d.Length % PacketSize != 0)
            {
                throw new InvalidDataException("XMA data is not whole 2048-byte packets");
            }
            int packets = d.Length / PacketSize;
            int[] count = new int[packets];
            const int payload = (PacketSize - 4) * 8;
            // logical bit position = packet * payload + bit inside the packet payload
            Func<long, int> read = delegate(long logical)
            {
                long packet = logical / payload, inside = logical % payload;
                return Bit(d, packet * PacketSize * 8 + 32 + inside);
            };
            long pos = -1;
            for (int p = 0; p < packets && pos < 0; p++)
            {
                uint offset = (Header(d, p) >> 11) & 0x7FFF;
                if (offset != 0x7FFF)
                {
                    pos = (long) p * payload + offset;
                }
            }
            long end = (long) packets * payload;
            while (pos >= 0 && pos + 15 <= end)
            {
                int length = 0;
                for (int i = 0; i < 15; i++)
                {
                    length = (length << 1) | read(pos + i);
                }
                if (length == 0x7FFF || length < 15)
                {
                    break;   // padding to the end of the packet / stream
                }
                count[pos / payload]++;
                pos += length;
            }
            return count;
        }

        // XMA1 packets -> XMA2 packets: the top 6 bits = frames starting in the packet, the 3 "metadata" bits = 1 (every
        // FM3 / FM4 / FH XMA2 packet checked has 1), the rest kept.
        public static byte[] Xma1ToXma2(byte[] d, out int frames)
        {
            int[] count = FramesPerPacket(d);
            byte[] r = (byte[]) d.Clone();
            frames = 0;
            for (int p = 0; p < count.Length; p++)
            {
                if (count[p] > 63)
                {
                    throw new InvalidDataException("more than 63 frames in one XMA packet");
                }
                frames += count[p];
                uint h = Header(d, p);
                h = (h & 0x03FFF8FF) | ((uint) count[p] << 26) | (1u << 8);
                int o = p * PacketSize;
                r[o] = (byte) (h >> 24);
                r[o + 1] = (byte) (h >> 16);
                r[o + 2] = (byte) (h >> 8);
                r[o + 3] = (byte) h;
            }
            return r;
        }

        // Decoded samples at the start of every 32 KB block, then the total (FSB4 seek entries).
        public static List<int> Xma2Seek(int[] framesPerPacket)
        {
            List<int> entries = new List<int>();
            int packetsPerBlock = BlockSize / PacketSize, frames = 0;
            for (int p = 0; p < framesPerPacket.Length; p++)
            {
                if (p % packetsPerBlock == 0)
                {
                    entries.Add(frames * 512);
                }
                frames += framesPerPacket[p];
            }
            entries.Add(frames * 512);
            return entries;
        }

        // FSB4 (FM4 / FH form) with every sample's XMA1 data turned to XMA2. recordSizeAt72: FM4 / FH true, FM3 false.
        // name: the bank file name, hashed into the GUID so the same FM2 bank always gives the same bytes (cars sharing a bank share the file).
        public static byte[] WriteFsb4Xma2(IList<Sample> samples, bool recordSizeAt72, uint headerFlags, string bankName)
        {
            List<byte[]> records = new List<byte[]>();
            List<byte[]> datas = new List<byte[]>();
            foreach (Sample s in samples)
            {
                int frames;
                byte[] x2 = Xma1ToXma2(s.Data, out frames);
                List<int> seek = Xma2Seek(FramesPerPacket(x2));
                if (frames * 512 < s.Length)
                {
                    throw new InvalidDataException(string.Format("{0}: {1} XMA frames for {2} samples", s.Name, frames, s.Length));
                }
                int size = 80 + 16 + 8 + 4 * seek.Count;
                byte[] r = new byte[size];
                BinaryWriter w = new BinaryWriter(new MemoryStream(r));
                w.Write((ushort) size);
                byte[] name = new byte[30];
                string n = s.Name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? s.Name.Substring(0, s.Name.Length - 4) : s.Name;
                Encoding.ASCII.GetBytes(n, 0, Math.Min(n.Length, 29), name, 0);
                w.Write(name);
                w.Write(s.Length);
                w.Write(x2.Length);
                w.Write(0);
                w.Write(s.Length - 1);
                w.Write(0x01000000);              // XMA (FM4 / FH mode; FM3's FSB4 keep 0x01100020)
                w.Write(s.Rate);
                w.Write((ushort) 255);
                w.Write((ushort) 128);
                w.Write((ushort) 128);
                w.Write((ushort) s.Channels);
                w.Write(1.0f);
                w.Write(10000.0f);
                w.Write(recordSizeAt72 ? size : 0);
                w.Write((ushort) 0);
                w.Write((ushort) 0);
                w.Write(0);
                w.Write(0);
                w.Write(0);
                w.Write(8 + 4 * seek.Count);
                w.Write(1);
                w.Write(seek.Count + 1);
                foreach (int e in seek)
                {
                    w.Write(e);
                }
                records.Add(r);
                datas.Add(x2);
            }
            int recordBytes = 0, dataBytes = 0;
            foreach (byte[] r in records)
            {
                recordBytes += r.Length;
            }
            foreach (byte[] x in datas)
            {
                dataBytes += x.Length;
            }
            // the data starts 32-byte aligned: zero padding after the last record, counted in the record bytes (every FM3 / FM4 /
            // FH FSB4 does it; without it the readers put every sample after the first 16 bytes off)
            int pad = (32 - (0x30 + recordBytes) % 32) % 32;
            recordBytes += pad;
            MemoryStream m = new MemoryStream();
            BinaryWriter o = new BinaryWriter(m);
            o.Write(Encoding.ASCII.GetBytes("FSB4"));
            o.Write(samples.Count);
            o.Write(recordBytes);
            o.Write(dataBytes);
            o.Write(0x00040000);
            o.Write(headerFlags);
            o.Write(new byte[8]);                 // hash: FM3 writes zeros
            using (System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create())
            {
                o.Write(md5.ComputeHash(Encoding.ASCII.GetBytes(bankName.ToLowerInvariant())));
            }
            foreach (byte[] r in records)
            {
                o.Write(r);
            }
            o.Write(new byte[pad]);
            foreach (byte[] x in datas)
            {
                o.Write(x);
            }
            return m.ToArray();
        }
    }
}
