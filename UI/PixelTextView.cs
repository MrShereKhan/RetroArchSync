using Android.Content;
using Android.Graphics;
using Android.Util;
using Android.Views;
using Android.Widget;

namespace RetroArchSync;

public sealed class PixelTextView : TextView
{
    static Typeface? menuTypeface;
    public static Typeface GetMenuTypeface(Context context) =>
        menuTypeface ??= Typeface.CreateFromAsset(context.Assets!, "Fonts/BoldPixels.ttf") ?? throw new InvalidOperationException("Menu font could not be loaded.");

    public static int FitMenuSize(Context context, IEnumerable<string> texts, int maxSize, int width, int height)
    {
        using var measure = new Paint { AntiAlias = false, SubpixelText = false };
        measure.SetTypeface(GetMenuTypeface(context));
        var labels = texts.ToArray();
        var size = Math.Max(8, maxSize / 8 * 8);
        measure.TextSize = size;
        bool Fits()
        {
            var metrics = measure.GetFontMetricsInt();
            return labels.All(text => measure.MeasureText(text) <= width) && (metrics == null || metrics.Bottom - metrics.Top <= height);
        }
        while (size > 8 && !Fits())
        {
            size -= 8;
            measure.TextSize = size;
        }
        return size;
    }

    public PixelTextView(Context context, string text, Color color, int size) : base(context)
    {
        Typeface = GetMenuTypeface(context);
        Text = text;
        SetTextColor(color);
        SetSingleLine(true);
        SetPadding(0, 0, 0, 0);
        SetIncludeFontPadding(false);
        Gravity = GravityFlags.Left | GravityFlags.CenterVertical;
        Paint!.AntiAlias = false;
        Paint.SubpixelText = false;
        ImportantForAccessibility = ImportantForAccessibility.No;
        SetTextSize(ComplexUnitType.Px, size);
    }
}
