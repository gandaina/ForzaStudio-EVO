namespace ForzaStudio
{
    using System;
    using System.Drawing;

    // A picture of the Game view: a texture file as the game has it (the graphics card decodes it, GameRenderer.Textures.cs), or a
    // bitmap made or picked in the program. The file's own blocks take an eighth to a quarter of a bitmap's memory.
    internal sealed class GamePicture : IDisposable
    {
        public readonly int Width, Height;
        public readonly XdsTexture File;
        public readonly Bitmap Image;
        public readonly float Opacity = -1f;        // over the picture's alpha; < 0 = its own

        public GamePicture(XdsTexture file, float opacity = -1f)
        {
            this.File = file;
            this.Opacity = opacity;
            this.Width = file.Width;
            this.Height = file.Height;
        }

        public GamePicture(Bitmap image)
        {
            this.Image = image;
            this.Width = image.Width;
            this.Height = image.Height;
        }

        // The same picture is sent to the card once, whoever asks for it.
        public override bool Equals(object other)
        {
            GamePicture one = other as GamePicture;
            return one != null && one.File == this.File && one.Image == this.Image && one.Opacity == this.Opacity;
        }

        public override int GetHashCode()
        {
            return ((object) this.File ?? this.Image).GetHashCode();
        }

        public void Dispose()
        {
            if (this.Image != null)
            {
                this.Image.Dispose();
            }
        }
    }
}
