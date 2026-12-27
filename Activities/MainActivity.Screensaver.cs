using Android.Views;

namespace RetroArchSync;

public partial class MainActivity
{
    const int ScreensaverIdleMs = 45_000;
    const int ScreensaverSlideMs = 10_000;

    ScreensaverView? screensaver;
    CancellationTokenSource? idleWatch;
    long lastInteraction;
    Keycode? wakeKey;

    // Typing, the confirmation window and copying must stay visible.
    bool ScreensaverBlocked => editingOverlay != null || configUpdateRunning || romCopyCancellation != null || resourceCancellation != null;

    public override void OnUserInteraction()
    {
        base.OnUserInteraction();
        lastInteraction = Environment.TickCount64;
    }

    void StartIdleWatch()
    {
        StopIdleWatch();
        lastInteraction = Environment.TickCount64;
        idleWatch = new CancellationTokenSource();
        _ = WatchIdle(idleWatch.Token);
    }

    void StopIdleWatch()
    {
        idleWatch?.Cancel();
        idleWatch?.Dispose();
        idleWatch = null;
        wakeKey = null;
        HideScreensaver();
    }

    async Task WatchIdle(CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                await Task.Delay(1000, cancellation);
                if (ScreensaverBlocked) lastInteraction = Environment.TickCount64;
                if (Environment.TickCount64 - lastInteraction >= ScreensaverIdleMs) await RunScreensaver(cancellation);
            }
        }
        catch (System.OperationCanceledException) { }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Screensaver: " + ex.GetType().Name);
            HideScreensaver();
        }
    }

    // Cycles through all backgrounds except the default one (index 0), starting after the current one. The chosen background is not changed.
    async Task RunScreensaver(CancellationToken cancellation)
    {
        var started = lastInteraction;
        var index = backgroundIndex;
        ScreensaverView? view = null;
        while (true)
        {
            index = index % (homeBackgrounds.Length - 1) + 1;
            var asset = homeBackgrounds[index];
            var bitmap = await Task.Run(() =>
            {
                using var stream = Assets!.Open(asset);
                return Android.Graphics.BitmapFactory.DecodeStream(stream);
            });
            var stopped = cancellation.IsCancellationRequested || lastInteraction != started
                || ScreensaverBlocked || (view != null && screensaver != view);
            if (stopped || bitmap == null)
            {
                bitmap?.Recycle();
                cancellation.ThrowIfCancellationRequested();
                if (!stopped) throw new InvalidOperationException("Background could not be decoded.");
                if (view != null && screensaver == view) HideScreensaver();
                return;
            }
            if (view == null)
            {
                view = new ScreensaverView(this);
                view.Click += (_, _) => HideScreensaver();
                ((ViewGroup)Window!.DecorView!).AddView(view, new ViewGroup.LayoutParams(-1, -1));
                screensaver = view;
            }
            view.ShowSlide(bitmap);
            await Task.Delay(ScreensaverSlideMs, cancellation);
        }
    }

    void HideScreensaver()
    {
        lastInteraction = Environment.TickCount64;
        if (screensaver is not { } view) return;
        screensaver = null;
        (view.Parent as ViewGroup)?.RemoveView(view);
        view.Release();
    }

    // The key that wakes the screen only hides the slides and does not act on the menu.
    bool HandleScreensaverKey(KeyEvent? e)
    {
        if (e == null) return false;
        if (wakeKey == e.KeyCode)
        {
            var newPress = e.Action == KeyEventActions.Down && e.RepeatCount == 0;
            if (e.Action == KeyEventActions.Up || newPress) wakeKey = null;
            if (!newPress) return true;
        }
        // Back reaches HandleBack through the system back callback.
        if (screensaver == null || e.KeyCode == Keycode.Back) return false;
        if (e.Action == KeyEventActions.Down) wakeKey = e.KeyCode;
        HideScreensaver();
        return true;
    }
}
