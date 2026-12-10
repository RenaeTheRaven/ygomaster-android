// System.Drawing.Bitmap is only used by the texture-dump helper (re-encode to PNG).
// Unity already hands it PNG bytes, so pass them through unchanged.
using System.IO;

namespace System.Drawing
{
    public class Image : IDisposable
    {
        readonly byte[] data;
        protected Image(byte[] data) { this.data = data; }
        public static Image FromStream(Stream stream)
        {
            using (MemoryStream ms = new MemoryStream()) { stream.CopyTo(ms); return new Bitmap(ms.ToArray()); }
        }
        public void Save(Stream stream, Imaging.ImageFormat format) { stream.Write(data, 0, data.Length); }
        public void Dispose() { }
    }

    public class Bitmap : Image { public Bitmap(byte[] data) : base(data) { } }
}

namespace System.Drawing.Imaging
{
    public sealed class ImageFormat
    {
        public static readonly ImageFormat Png = new ImageFormat();
    }
}
