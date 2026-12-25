using Android.Graphics;

namespace RetroArchSync;

static class MenuBackdrop
{
    public static Bitmap CreateBlurred(Bitmap source)
    {
        const int width = 480;
        const int height = 270;
        var small = Bitmap.CreateScaledBitmap(source, width, height, true)!;
        var pixels = new int[width * height];
        var scratch = new int[pixels.Length];
        small.GetPixels(pixels, 0, width, 0, 0, width, height);
        if (!ReferenceEquals(small, source)) small.Dispose();

        for (var pass = 0; pass < 2; pass++)
        {
            BlurLines(pixels, scratch, width, height, 4, true);
            BlurLines(scratch, pixels, width, height, 4, false);
        }

        var result = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)!;
        result.SetPixels(pixels, 0, width, 0, 0, width, height);
        return result;
    }

    static void BlurLines(int[] source, int[] destination, int width, int height, int radius, bool horizontal)
    {
        var length = horizontal ? width : height;
        var lines = horizontal ? height : width;
        var stride = horizontal ? 1 : width;
        var count = radius * 2 + 1;
        for (var line = 0; line < lines; line++)
        {
            var start = horizontal ? line * width : line;
            int red = 0, green = 0, blue = 0;
            void AddPixel(int position, int sign)
            {
                var color = source[start + Math.Clamp(position, 0, length - 1) * stride];
                red += ((color >> 16) & 255) * sign;
                green += ((color >> 8) & 255) * sign;
                blue += (color & 255) * sign;
            }
            for (var offset = -radius; offset <= radius; offset++) AddPixel(offset, 1);
            for (var position = 0; position < length; position++)
            {
                destination[start + position * stride] = unchecked((int)0xff000000)
                    | (red / count << 16) | (green / count << 8) | blue / count;
                AddPixel(position - radius, -1);
                AddPixel(position + radius + 1, 1);
            }
        }
    }
}
