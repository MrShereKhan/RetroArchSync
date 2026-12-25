using Android.Content;
using Android.Graphics;
using Android.Views;

namespace RetroArchSync;

public sealed class PixelBackArrow : View
{
    static readonly string[] Rows =
    {
        "000010000", "000110000", "001100000", "011111111", "111111111",
        "011111111", "001100000", "000110000", "000010000"
    };
    readonly Paint paint = new() { AntiAlias = false, Color = Color.Rgb(255, 250, 235) };

    public PixelBackArrow(Context context) : base(context) => ImportantForAccessibility = ImportantForAccessibility.No;

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var pixel = Math.Min(Width, Height) / 9;
        if (pixel < 1) return;
        var left = (Width - pixel * 9) / 2;
        var top = (Height - pixel * 9) / 2;
        for (var y = 0; y < 9; y++)
            for (var x = 0; x < 9; x++)
                if (Rows[y][x] == '1')
                    canvas.DrawRect(left + x * pixel, top + y * pixel, left + (x + 1) * pixel, top + (y + 1) * pixel, paint);
    }
}
