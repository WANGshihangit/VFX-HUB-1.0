using System;
#if UNITY_EDITOR
using UnityEngine;
#endif

namespace VFXHub
{
    // Minimal TGA reader: ImageConversion.LoadImage only handles png/jpg, so library-side
    // .tga textures (common in effect packs) would otherwise render as blank cards.
    public static class TgaDecoder
    {
#if UNITY_EDITOR
        public static Texture2D Decode(byte[] data)
        {
            var pixels = Read(data, out var width, out var height);
            if (pixels == null) return null;
            var colors = Array.ConvertAll(pixels, p => new Color32(p.R, p.G, p.B, p.A));
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.SetPixels32(colors);
            texture.Apply(false, false);
            return texture;
        }
#endif

        internal readonly struct Pixel
        {
            public readonly byte R, G, B, A;
            internal Pixel(byte r, byte g, byte b, byte a) { R = r; G = g; B = b; A = a; }
        }

        internal static Pixel[] Read(byte[] data, out int width, out int height)
        {
            width = height = 0;
            if (data == null || data.Length < 18) return null;
            int imageType = data[2];
            width = data[12] | (data[13] << 8);
            height = data[14] | (data[15] << 8);
            int bpp = data[16];
            byte descriptor = data[17];
            if (width <= 0 || height <= 0 || width > 4096 || height > 4096) return null;
            if (imageType != 2 && imageType != 3 && imageType != 9 && imageType != 10) return null;
            if (bpp != 8 && bpp != 24 && bpp != 32) return null;

            int bytesPerPixel = bpp / 8;
            int total = width * height;
            var fileOrder = new Pixel[total];
            int p = 18 + data[0];

            bool rle = imageType == 9 || imageType == 10;
            if (!rle)
            {
                if (p + total * bytesPerPixel > data.Length) return null;
                for (int i = 0; i < total; i++, p += bytesPerPixel)
                    fileOrder[i] = ReadPixel(data, p, bpp, descriptor);
            }
            else
            {
                int i = 0;
                while (i < total && p < data.Length)
                {
                    int packet = data[p++];
                    int count = (packet & 0x7F) + 1;
                    if ((packet & 0x80) != 0)
                    {
                        if (p + bytesPerPixel > data.Length) return null;
                        var color = ReadPixel(data, p, bpp, descriptor);
                        p += bytesPerPixel;
                        for (int k = 0; k < count && i < total; k++) fileOrder[i++] = color;
                    }
                    else
                    {
                        if (p + count * bytesPerPixel > data.Length) return null;
                        for (int k = 0; k < count && i < total; k++)
                        {
                            fileOrder[i++] = ReadPixel(data, p, bpp, descriptor);
                            p += bytesPerPixel;
                        }
                    }
                }
                if (i < total) return null;
            }

            // Pixel[0] is the bottom-left pixel; TGA default origin is bottom-left too.
            return (descriptor & 0x20) != 0 ? FlipRows(fileOrder, width, height) : fileOrder;
        }

        private static Pixel ReadPixel(byte[] d, int p, int bpp, byte descriptor)
        {
            if (bpp == 32)
            {
                byte alpha = (byte)(descriptor & 0x0F);
                return new Pixel(d[p + 2], d[p + 1], d[p], alpha == 0 ? (byte)255 : d[p + 3]);
            }
            if (bpp == 24) return new Pixel(d[p + 2], d[p + 1], d[p], 255);
            byte gray = d[p];
            return new Pixel(gray, gray, gray, 255);
        }

        private static Pixel[] FlipRows(Pixel[] source, int width, int height)
        {
            var result = new Pixel[source.Length];
            for (int row = 0; row < height; row++)
                Array.Copy(source, (height - 1 - row) * width, result, row * width, width);
            return result;
        }
    }
}
