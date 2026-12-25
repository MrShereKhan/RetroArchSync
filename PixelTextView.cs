using Android.Content;
using Android.Graphics;
using Android.Util;
using Android.Views;
using Android.Widget;

namespace RetroArchSync;

public sealed class PixelTextView : TextView
{
    static Typeface? menuTypeface;
    readonly int preferredSize;

    public PixelTextView(Context context, string text, Color color, int size) : base(context)
    {
        preferredSize = Math.Max(8, size / 8 * 8);
        menuTypeface ??= Typeface.CreateFromAsset(context.Assets!, "Fonts/WhoThsFont-Regular.ttf");
        Typeface = menuTypeface;
        Text = text;
        SetTextColor(color);
        SetSingleLine(true);
        SetPadding(0, 0, 0, 0);
        SetIncludeFontPadding(false);
        Gravity = GravityFlags.Left | GravityFlags.CenterVertical;
        Paint!.AntiAlias = false;
        Paint.SubpixelText = false;
        ImportantForAccessibility = ImportantForAccessibility.No;
        SetTextSize(ComplexUnitType.Px, preferredSize);
    }

    protected override void OnSizeChanged(int width, int height, int oldWidth, int oldHeight)
    {
        base.OnSizeChanged(width, height, oldWidth, oldHeight);
        if (width <= 0 || height <= 0) return;
        var size = preferredSize;
        SetTextSize(ComplexUnitType.Px, size);
        while (size > 8 && (Paint!.MeasureText(Text ?? "") > width || LineHeight > height))
        {
            size -= 8;
            SetTextSize(ComplexUnitType.Px, size);
        }
    }
}
