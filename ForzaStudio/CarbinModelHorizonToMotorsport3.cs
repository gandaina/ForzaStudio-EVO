namespace ForzaStudio
{
    using System;

    // DIRECT PORTS phase 1 (docs/DIRECT_PORTS.md, user rule 2026-12-10: no port goes through FM4): an FH1 / FH2 model (car
    // file, wheel or brake) written in FM3's layout straight from the FH file, with no FM4 form in between. Same bytes as
    // the old chain ConvertHorizonToMotorsport4 + ConvertMotorsport4ToMotorsport3 (fm3file: Supra FH1 + FH2, 20 random cars,
    // random wheels). Field by field:
    //  - header: FH's prefix + the format block both games share; in car files it comes after the 0x50 bytes AND FH's light
    //    records (count at 0x154, 0x20 bytes each; FM3 has no light records); FH's version word is 0x11 (Motorsport3Head);
    //  - sections (HorizonSectionToMotorsport3, then the FM3 section step every source shares): Unk1c 1.0 (FM3 keeps it on
    //    wheels and flagged parts, Motorsport3PartFlag), FH's 3 words (PostName, AfterSubs) = FM3's 2, FH's subsection 4 =
    //    FM3's 3, FH's index word goes;
    //  - vertices: read in FH's 28-byte layout (ReadNeutral), written by WriteMotorsport3Vertices; FH damage words are
    //    converted from their move (DamageWords); the wheel morph table is the same in both games.
    public partial class CarbinModel
    {
        public string ConvertHorizonToMotorsport3()
        {
            if (!this.IsHorizon)
            {
                throw new InvalidOperationException("Not a Forza Horizon model.");
            }
            foreach (Section section in this.Sections)
            {
                foreach (SubSection sub in section.SubSections)
                {
                    if (sub.Stripped != null)
                    {
                        throw new NotSupportedException(section.Name + ": stripped FH subsections (no index list) have no FM3 form.");
                    }
                }
            }
            bool brake = this.Type == 1;
            bool wheel = this.Type == 3;
            byte[] head;
            if (brake || wheel)
            {
                int format = brake ? 4 : 0x18;
                head = Motorsport3Head(this.Head, format, format + (brake ? 0 : 48), 0x11, brake, wheel);
            }
            else
            {
                int lights = (int) ReadU32(this.Head, 0x154);
                head = Motorsport3Head(this.Head, 0x104, 0x158 + (lights * 0x20), 0x11, false, false);
            }
            return this.WriteMotorsport3(head, true);
        }

        // The FH-only words of a section in FM3's values, before the FM3 section step every source shares.
        private static void HorizonSectionToMotorsport3(Section section)
        {
            section.Unk1c[0] = 0x3F;
            section.Unk1c[1] = 0x80;
            section.Unk1c[2] = 0;
            section.Unk1c[3] = 0;
            foreach (byte[] word in new byte[][] { section.PostName, section.AfterSubs })
            {
                if (word != null && word.Length >= 4 && ReadU32(word, 0) == 3)
                {
                    word[3] = 2;
                }
            }
            foreach (SubSection sub in section.SubSections)
            {
                if (sub.Three == 4)
                {
                    sub.Three = 3;
                }
                sub.IndexWord = 0;
            }
        }
    }
}
