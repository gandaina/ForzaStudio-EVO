namespace ForzaStudio
{
    using Microsoft.Xna.Framework;
    using System;

    // The one rule on materials, for the red names of the model tree, the viewport and the Game view: a material draws only where the
    // game's own cars use it in a model of that kind and LOD (Fm4MaterialUse, ShaderProfiles). Elsewhere the game draws it black, also
    // when its shader files have a technique of that name (lights_amber, Bentley_paint).
    internal static class MaterialRule
    {
        // type: CarbinModel.Type, 1 = a brake; wheels: a model of Media\wheels.
        public static bool IsUsed(ShaderProfile profile, int type, bool wheels, string file, int lod, string part, string material)
        {
            if (profile == ShaderProfile.Unknown || string.IsNullOrEmpty(material))
            {
                return true;        // nothing to compare with
            }
            if (type == 1 && profile == ShaderProfile.Fm4)
            {
                return CarPort.IsFm4Material(material, 1);
            }
            uint level = (uint) Math.Max(0, lod);
            // A "wheel" part inside a car model of another game: FM2's DLC cars (FER_F50GT1_DLC and the others) keep the wheel in the car
            // carbin, while the lists were measured on the base cars, whose wheels are in Media\wheels. Its materials (rim, tire,
            // inner_rim, blur_rim, blur_lip) are the game's wheel materials, not car ones.
            if (!wheels && profile != ShaderProfile.Fm4 && string.Equals(part, "wheel", StringComparison.OrdinalIgnoreCase)
                && ShaderProfiles.IsUsed(profile, Fm4MaterialUse.ListName(true, file, level), material))
            {
                return true;
            }
            return ShaderProfiles.IsUsed(profile, Fm4MaterialUse.ListName(wheels, file, level), material);
        }

        // What the game shows in its place.
        public static GameMaterial Black()
        {
            GameMaterial black = new GameMaterial();
            black.PlainColour = true;
            black.Tint = new Vector3(0.004f);
            return black;
        }
    }
}
