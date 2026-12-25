using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace RetroArchSync;

// The surface is a separate child so icons and text can be added independently.
public sealed class PixelMenuButton : FrameLayout
{
    public PixelMenuButton(Context context, int iconResource, bool compact, string title, string? subtitle, int titleSize, int subtitleSize,
        Bitmap? backdrop, float x, float y, float width, float height) : base(context)
    {
        var surface = new ButtonSurface(context, backdrop, x, y, width, height);
        AddView(surface, new LayoutParams(-1, -1));
        var screenWidth = context.Resources?.DisplayMetrics?.WidthPixels ?? 0;
        var iconWidth = (int)(screenWidth * (compact ? .045f : .09f));
        var icon = new ImageView(context) { ImportantForAccessibility = ImportantForAccessibility.No };
        icon.SetImageResource(iconResource);
        icon.Drawable?.SetFilterBitmap(false);
        icon.SetScaleType(ImageView.ScaleType.FitCenter);
        var iconLayout = new LayoutParams(iconWidth, (int)(iconWidth * 1.05f), GravityFlags.Left | GravityFlags.CenterVertical);
        iconLayout.LeftMargin = (int)(screenWidth * (compact ? .012f : .022f));
        AddView(icon, iconLayout);

        var labels = new LinearLayout(context) { Orientation = Orientation.Vertical };
        labels.SetGravity(GravityFlags.CenterVertical);
        labels.ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;
        var labelLayout = new LayoutParams(-1, -1);
        labelLayout.LeftMargin = (int)(screenWidth * (compact ? .072f : .14f));
        labelLayout.RightMargin = (int)(screenWidth * .015f);
        AddView(labels, labelLayout);
        labels.AddView(new PixelTextView(context, title, Color.Rgb(255, 250, 235), titleSize),
            new LinearLayout.LayoutParams(-1, (int)(screenWidth * .05f)));
        if (!string.IsNullOrEmpty(subtitle))
        {
            var subtitleLayout = new LinearLayout.LayoutParams(-1, (int)(screenWidth * .033f));
            subtitleLayout.TopMargin = (int)(screenWidth * .002f);
            labels.AddView(new PixelTextView(context, subtitle, Color.Rgb(197, 232, 250), subtitleSize), subtitleLayout);
        }
        FocusChange += (_, e) => surface.SetFocused(e.HasFocus);
    }

    internal sealed class ButtonSurface : View
    {
        readonly Paint paint = new() { AntiAlias = false };
        readonly Paint bitmapPaint = new() { FilterBitmap = true };
        readonly Bitmap? backdrop;
        readonly float x, y, width, height;
        readonly float pixel;
        bool focused;

        public ButtonSurface(Context context, Bitmap? backdrop, float x, float y, float width, float height) : base(context)
        {
            this.backdrop = backdrop;
            this.x = x; this.y = y; this.width = width; this.height = height;
            pixel = Math.Max(1, (float)Math.Round(context.Resources?.DisplayMetrics?.Density ?? 1));
            ImportantForAccessibility = ImportantForAccessibility.No;
        }

        public void SetFocused(bool value)
        {
            focused = value;
            Invalidate();
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            if (Width < pixel * 12 || Height < pixel * 12) return;

            using var panel = CreatePanel(pixel * 4, pixel * 4, Width - pixel * 4, Height - pixel * 4);
            if (backdrop != null && !backdrop.IsRecycled)
            {
                using var source = new Rect((int)(x * backdrop.Width), (int)(y * backdrop.Height),
                    (int)((x + width) * backdrop.Width), (int)((y + height) * backdrop.Height));
                using var destination = new RectF(0, 0, Width, Height);
                var checkpoint = canvas.Save();
                canvas.ClipPath(panel);
                canvas.DrawBitmap(backdrop, source, destination, bitmapPaint);
                canvas.RestoreToCount(checkpoint);
            }
            paint.SetStyle(Paint.Style.Fill);
            paint.Color = Color.Argb(focused ? 170 : 150, 12, 23, 43);
            canvas.DrawPath(panel, paint);

            paint.SetStyle(Paint.Style.Stroke);
            paint.StrokeWidth = pixel * (focused ? 7 : 5);
            paint.Color = Color.Argb(165, 5, 12, 25);
            canvas.DrawPath(panel, paint);
            paint.StrokeWidth = pixel * (focused ? 4 : 3);
            paint.Color = focused ? Color.Rgb(75, 255, 223) : Color.Argb(225, 166, 190, 219);
            canvas.DrawPath(panel, paint);
        }

        Android.Graphics.Path CreatePanel(float left, float top, float right, float bottom)
        {
            var step = pixel;
            var path = new Android.Graphics.Path();
            path.MoveTo(left + step * 2, top);
            path.LineTo(right - step * 2, top);
            path.LineTo(right - step * 2, top + step);
            path.LineTo(right - step, top + step);
            path.LineTo(right - step, top + step * 2);
            path.LineTo(right, top + step * 2);
            path.LineTo(right, bottom - step * 2);
            path.LineTo(right - step, bottom - step * 2);
            path.LineTo(right - step, bottom - step);
            path.LineTo(right - step * 2, bottom - step);
            path.LineTo(right - step * 2, bottom);
            path.LineTo(left + step * 2, bottom);
            path.LineTo(left + step * 2, bottom - step);
            path.LineTo(left + step, bottom - step);
            path.LineTo(left + step, bottom - step * 2);
            path.LineTo(left, bottom - step * 2);
            path.LineTo(left, top + step * 2);
            path.LineTo(left + step, top + step * 2);
            path.LineTo(left + step, top + step);
            path.LineTo(left + step * 2, top + step);
            path.Close();
            return path;
        }
    }
}
