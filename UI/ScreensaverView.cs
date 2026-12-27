using Android.Content;
using Android.Graphics;
using Android.Widget;

namespace RetroArchSync;

// Full-screen slides that fade into each other. Owns the bitmaps it is given.
public sealed class ScreensaverView : FrameLayout
{
    const int FadeMs = 1200;
    ImageView? current;
    Bitmap? currentBitmap, previousBitmap;

    public ScreensaverView(Context context) : base(context)
    {
        Clickable = true;
        Focusable = false;
    }

    public void ShowSlide(Bitmap bitmap)
    {
        // The interval between slides is longer than the fade, so the previous slide fully covers the older one.
        while (ChildCount > 1) RemoveViewAt(0);
        previousBitmap?.Recycle();
        previousBitmap = currentBitmap;

        var slide = new ImageView(Context) { Alpha = 0 };
        slide.SetScaleType(ImageView.ScaleType.FitXy);
        slide.SetImageBitmap(bitmap);
        AddView(slide, new LayoutParams(-1, -1));
        current = slide;
        currentBitmap = bitmap;
        slide.Animate()!.Alpha(1)!.SetDuration(FadeMs)!.Start();
    }

    // Call after the view is removed from its parent.
    public void Release()
    {
        current?.Animate()?.Cancel();
        current = null;
        RemoveAllViews();
        previousBitmap?.Recycle();
        currentBitmap?.Recycle();
        previousBitmap = currentBitmap = null;
    }
}
