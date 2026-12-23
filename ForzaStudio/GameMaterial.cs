namespace ForzaStudio
{
    using Microsoft.Xna.Framework;

    // What switches a lamp on.
    internal enum GameLamp
    {
        None,
        Brake,
        Tail,
        Head,
        Reverse,
        Indicator
    }

    // One of the car's light records (FH1, FH2: main carbin, docs/FH_vs_FM4_CARBIN.md 8).
    internal sealed class GameLight
    {
        public Vector3 Position, Direction, Colour;
        public float Size;
        public GameLamp Lamp;
    }

    // What one mesh of the Game view is made of. Colours are linear, 0..1.
    internal sealed class GameMaterial
    {
        public GamePicture Colour;              // null = the tint alone
        public GamePicture Normal;              // _NRM / _BUMP: X in red, Y in green
        public bool ColourSecondUv;
        public bool NormalSecondUv;
        public float UvScale = 1f;
        public float Bump = 1f;             // strength of the relief (CockpitBumpScale)
        public float NormalScale = 1f;      // how often the normal map repeats (CockpitNormalScale, CarbonFiberScale)
        public float NormalBias;            // its mip bias (CockpitBumpBias, CarbonFiberMipBias)
        public bool Weave;                  // carbon: the colour texture's alpha says which way the thread runs, the colour goes from Tint to Second with the angle
        public bool Mottle;                 // suede: Normal is the clouds picture, its blue goes from Light to Dark
        public float Light = 1f, Dark;      // MottleLight / MottleDark; a red lens: LightValues / DarkValues
        public bool Tinted;                 // caliper: the picture times Second where its alpha is 0
        public Vector3 Second;
        public bool Painted;                // the colour texture's alpha is the paint mask: 0 = paint, 1 = texture (body's pixel shader)
        public bool Blended;                // drawn after the others; the texture's alpha is the opacity
        public bool AlphaIsOpacity;
        public bool Cutout;                 // a grille or a badge: holes, and it hides what is behind it
        public bool AlphaFromNormal;        // stitching: the opacity is the normal map's alpha
        public bool Filter;                 // a coloured lens: what is behind times the picture + Tint, then its reflection
        public bool PlainColour;            // no colour texture: the tint alone
        public float MaxOpacity = 1f;       // GlassMaxOpacity
        public Vector3 Tint = Vector3.One;
        public float Opacity = 1f;          // of a blended mesh seen straight on, where the texture does not say
        public float Rough = 0.55f;
        public float Metal;
        public float Coat;                  // clear coat: FresnelScalar
        public float CoatBase = 0.06f;      // what it mirrors seen straight on: ((FresnelIndex - 1) / (FresnelIndex + 1)) squared
        public float Shine = 0.04f;         // the same for the material under it
        public float Mirrored = 1f;         // CubeScale
        public Vector3? OwnPaint;           // a fixed paint; null = the car's colour
        public Vector4 Flakes;              // metallic paint: SpecularAmount2, SpecularPower2, SpecularAmount3, SpecularPower3
        public Vector4 TwoTone, MetalTone;  // the colour the paint turns to, and how much
        public Vector4 ToneShape = new Vector4(5f, 0f, 5f, 0f);     // TwoTonePower, TwoToneBias, MetalPower, MetalBias
        public float Glow;
        public GameLamp Lamp;               // lit with the brakes, the headlights...
        public bool LampBoth;               // dim with the headlights, bright with the brakes
        public Vector3 LampColour = Vector3.One;

        public GameMaterial Copy()
        {
            return (GameMaterial) this.MemberwiseClone();
        }
    }
}
