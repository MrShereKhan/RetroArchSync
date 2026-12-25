using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace RetroArchSync;

// The surface is a separate child so icons and text can be added independently.
public sealed class PixelMenuButton : FrameLayout
{
    public PixelMenuButton(Context context, int iconResource, bool compact) : base(context)
    {
        var surface = new ButtonSurface(context);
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
        FocusChange += (_, e) => surface.SetFocused(e.HasFocus);
    }

    sealed class ButtonSurface : View
    {
        readonly Paint paint = new() { AntiAlias = false };
        readonly float pixel;
        bool focused;

        public ButtonSurface(Context context) : base(context)
        {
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
            paint.SetStyle(Paint.Style.Fill);
            paint.Color = Color.Argb(focused ? 165 : 130, 12, 23, 43);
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
