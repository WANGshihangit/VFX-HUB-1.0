using System;
using UnityEngine;

namespace VFXHub
{
    // Minimal TGA reader: ImageConversion.LoadImage only handles png/jpg, so library-side
    // .tga textures (common in effect packs) would otherwise render as blank cards.
    public static class TgaDecoder
    {
        public static Texture2D Decode(byte[] data)
        {
            if (data == null || data.Length < 18) return null;
            int imageType = data[2];
            int width = data[12] | (data[13] << 8);
            int height = data[14] | (data[15] << 8);
            int bpp = data[16];
            byte descriptor = data[17];
            if (width <= 0 || height <= 0 || width > 4096 || height > 4096) return null;
            if (imageType != 2 && imageType != 3 && imageType != 9 && imageType != 10) return null;
            if (bpp != 8 && bpp != 24 && bpp != 32) return null;

            int bytesPerPixel = bpp / 8;
            int total = width * height;
            var fileOrder = new Color32[total];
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

            // Color32[0] is the bottom-left pixel; TGA default origin is bottom-left too.
            var pixels = (descriptor & 0x20) != 0 ? FlipRows(fileOrder, width, height) : fileOrder;

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Color32 ReadPixel(byte[] d, int p, int bpp, byte descriptor)
        {
            if (bpp == 32)
            {
                byte alpha = (byte)(descriptor & 0x0F);
                return new Color32(d[p + 2], d[p + 1], d[p], alpha == 0 ? (byte)255 : d[p + 3]);
            }
            if (bpp == 24) return new Color32(d[p + 2], d[p + 1], d[p], 255);
            byte gray = d[p];
            return new Color32(gray, gray, gray, 255);
        }

        private static Color32[] FlipRows(Color32[] source, int width, int height)
        {
            var result = new Color32[source.Length];
            for (int row = 0; row < height; row++)
                Array.Copy(source, (height - 1 - row) * width, result, row * width, width);
            return result;
        }
    }
}
