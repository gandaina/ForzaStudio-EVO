using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ForzaStudio
{
    // Copy Part into an FH1 / FH2 car (Dan 2027-01-01: what Copy Part does for FM4 it does for FM3, FH1 and FH2).
    // The import and its checks run on the FM4 form of this car's files (TargetAsMotorsport4, memory only), then only the copied and the
    // replaced parts go into the car's own file (GameForm.Back): every other part keeps every byte, stripped meshes included.
    // From another FH car (SourceNative: its own files) the part is taken as it is: crash deformation, UVs, normals and light.
    public partial class PartImport
    {
        private void RunHorizon()
        {
            if (this.TargetAsMotorsport4 == null)
            {
                this.TargetAsMotorsport4 = new Dictionary<string, byte[]>();
                foreach (KeyValuePair<string, byte[]> pair in this.Target)
                {
                    this.TargetAsMotorsport4[pair.Key] = GameForm.ToMotorsport4(pair.Value);
                }
            }
            foreach (KeyValuePair<string, byte[]> pair in this.Target)
            {
                // a part made of stripped meshes only has no FM4 form: its name is taken all the same
                foreach (CarbinModel.Section section in new CarbinModel(pair.Value, true).Sections)
                {
                    if (this.Steps.Exists(delegate(Step s) { return s.NewName == section.Name && s.Replaced != section.Name; }) && (this.OnlyFile == null || this.OnlyFile == pair.Key))
                    {
                        throw new InvalidOperationException("This car already has a part named " + section.Name + ": replace it or use another name.");
                    }
                }
            }
            PartImport form = new PartImport();
            form.Source = this.Source;
            form.Target = this.TargetAsMotorsport4;
            form.Steps = this.Steps;
            form.OnlyFile = this.OnlyFile;
            form.SourceFile = this.SourceFile;
            form.Run();
            this.Log.AddRange(form.Log);
            this.Warnings.AddRange(form.Warnings);
            this.Moves.AddRange(form.Moves);

            Dictionary<string, byte[]> result = new Dictionary<string, byte[]>();
            foreach (KeyValuePair<string, byte[]> pair in form.Result)
            {
                byte[] bytes = GameForm.Back(this.Target[pair.Key], this.TargetAsMotorsport4[pair.Key], pair.Value);
                byte[] nativeBytes;
                string nativeKey = (this.OnlyFile != null) ? (this.SourceFile ?? this.OnlyFile) : pair.Key;
                if (this.SourceNative != null && this.SourceNative.TryGetValue(nativeKey, out nativeBytes) && GameForm.Family(nativeBytes) == CarbinFamily.Horizon)
                {
                    bytes = this.TakeNative(bytes, new CarbinModel(PartSource.WithoutStripped(nativeBytes), true), pair.Key);
                }
                CarbinModel check = new CarbinModel(bytes, true), made = new CarbinModel(pair.Value);
                check.CheckDrawLists();
                foreach (Step step in this.Steps)
                {
                    CarbinModel.Section got = check.Find(step.NewName), want = made.Find(step.NewName);
                    if (want != null && (got == null || got.Lod.Count != want.Lod.Count || got.Lod0.Count != want.Lod0.Count || got.SubSections.Count != want.SubSections.Count))
                    {
                        throw new InvalidOperationException(FileLabel(pair.Key) + ": " + step.NewName + " is not whole in this car's own format.");
                    }
                }
                result[pair.Key] = bytes;
            }
            this.Result = result;
        }

        // The copied parts again, from the FH source's own file (same kind of file only: a main model's LOD 1 used up close has no such part).
        private byte[] TakeNative(byte[] bytes, CarbinModel native, string key)
        {
            CarbinModel model = new CarbinModel(bytes, true);
            if (native.DrawLists.Count != model.DrawLists.Count)
            {
                return bytes;
            }
            for (int i = 0; i < this.Steps.Count; i++)
            {
                Step step = this.Steps[i];
                if (native.Find(step.Part) == null || model.Find(step.NewName) == null)
                {
                    continue;
                }
                model.RemoveSection(step.NewName);
                model.ImportSection(native, step.Part, step.NewName, false);
                bool moved = this.Moves[i] != Matrix.Identity && (step.MoveIn == null || step.MoveIn.Contains(key));
                if (moved)
                {
                    model.TransformSection(step.NewName, this.Moves[i]);
                }
                this.Log.Add(FileLabel(key) + ": " + step.NewName + ": the source's own Forza Horizon data" + (moved ? ", moved" : ", as it is"));
            }
            model.CheckDrawLists();
            return model.ToBytes();
        }
    }
}
