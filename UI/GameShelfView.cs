using Android.Content;
using Android.Graphics;
using Android.Views;

namespace RetroArchSync;

// One row of covers with the selected game large in the middle. All sizes are for a 1920x1080 picture that is scaled to the screen.
sealed class GameShelfView : View
{
    const float ScreenWidth = 1920, ScreenHeight = 1080;
    const float CoverWidth = 512, CoverHeight = 707, CoverCenterY = 454;
    const int LoadDistance = 5, KeepDistance = 9;

    // Offset from the middle, size and brightness of a cover by its distance from the selected one.
    static readonly (float Offset, float Scale, float Light)[] Steps =
        { (0, 1f, 1f), (470, .68f, .75f), (808, .523f, .5f), (1130, .42f, .35f) };

    static readonly Color Cream = Color.Rgb(255, 250, 235), LightBlue = Color.Rgb(197, 232, 250), Cyan = Color.Rgb(75, 255, 223);
    static readonly Color Outline = Color.Rgb(58, 13, 18);

    readonly Paint picturePaint = new() { FilterBitmap = true, AntiAlias = true };
    readonly Paint shapePaint = new() { AntiAlias = true };
    readonly Paint titlePaint = new() { AntiAlias = true, TextAlign = Paint.Align.Center };
    readonly Paint labelPaint = new() { AntiAlias = true };
    readonly ColorFilter[] lights = Enumerable.Range(0, 17)
        .Select(i => (ColorFilter)new LightingColorFilter(Color.Rgb(i * 255 / 16, i * 255 / 16, i * 255 / 16), 0)).ToArray();
    readonly Rect source = new();
    readonly RectF target = new();
    readonly Dictionary<int, Bitmap?> covers = new();

    GameShelf shelf = null!;
    Bitmap? background;
    bool hasOtherConsoles, loading, released;
    int selected;
    float position;
    long lastFrame;

    public GameShelfView(Context context) : base(context)
    {
        Focusable = true;
        FocusableInTouchMode = true;
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) DefaultFocusHighlightEnabled = false;
        titlePaint.SetTypeface(Typeface.CreateFromAsset(context.Assets!, "Fonts/Bungee-Regular.ttf"));
        labelPaint.SetTypeface(PixelTextView.GetMenuTypeface(context));
    }

    public Game CurrentGame => shelf.Games[selected];

    // Takes ownership of the background.
    public void Show(GameShelf newShelf, int index, Bitmap? newBackground, bool otherConsoles)
    {
        var previous = background;
        shelf = newShelf;
        background = newBackground;
        hasOtherConsoles = otherConsoles;
        selected = Math.Clamp(index, 0, newShelf.Games.Count - 1);
        position = selected;
        ClearCovers();
        previous?.Recycle();
        SelectionChanged();
    }

    public bool Move(int step, bool wrap)
    {
        var next = selected + step;
        if (next < 0 || next >= shelf.Games.Count)
        {
            if (!wrap || shelf.Games.Count < 2) return false;
            next = next < 0 ? shelf.Games.Count - 1 : 0;
            position = next;
        }
        selected = next;
        SelectionChanged();
        return true;
    }

    // Call after the view is removed from the screen.
    public void Release()
    {
        released = true;
        ClearCovers();
        background?.Recycle();
        background = null;
    }

    void SelectionChanged()
    {
        ContentDescription = CurrentGame.Title;
        lastFrame = 0;
        Invalidate();
        _ = LoadCovers();
    }

    void ClearCovers()
    {
        foreach (var cover in covers.Values) cover?.Recycle();
        covers.Clear();
    }

    // Decodes one cover at a time, starting with the nearest one.
    async Task LoadCovers()
    {
        if (loading) return;
        loading = true;
        try
        {
            while (!released && NextCover() is int index)
            {
                var from = shelf;
                var path = from.Games[index].CoverPath;
                var cover = await Task.Run(() => Decode(path));
                if (released || !ReferenceEquals(from, shelf)) { cover?.Recycle(); continue; }
                covers[index] = cover;
                foreach (var far in covers.Keys.Where(i => Math.Abs(i - selected) > KeepDistance && Math.Abs(i - position) > KeepDistance).ToArray())
                {
                    covers[far]?.Recycle();
                    covers.Remove(far);
                }
                Invalidate();
            }
        }
        catch (Exception ex) { Android.Util.Log.Warn("RetroArchSync", "Covers: " + ex.GetType().Name); }
        finally { loading = false; }
    }

    int? NextCover()
    {
        for (var distance = 0; distance <= LoadDistance; distance++)
            foreach (var index in new[] { selected + distance, selected - distance })
                if (index >= 0 && index < shelf.Games.Count && !covers.ContainsKey(index)) return index;
        return null;
    }

    static Bitmap? Decode(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var options = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(path, options);
            var sample = 1;
            while (options.OutHeight / (sample * 2) >= CoverHeight || options.OutWidth / (sample * 2) >= CoverHeight) sample *= 2;
            options.InJustDecodeBounds = false;
            options.InSampleSize = sample;
            return BitmapFactory.DecodeFile(path, options);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Cover: " + ex.GetType().Name);
            return null;
        }
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (released || shelf == null || Width == 0 || Height == 0) return;
        MoveCovers();
        canvas.Save();
        canvas.Scale(Width / ScreenWidth, Height / ScreenHeight);

        picturePaint.SetColorFilter(null);
        target.Set(0, 0, ScreenWidth, ScreenHeight);
        if (background is { IsRecycled: false }) canvas.DrawBitmap(background, null, target, picturePaint);
        canvas.DrawColor(Color.Argb(153, 0, 0, 0));

        // The selected cover is drawn last, over its neighbours.
        for (var distance = 4; distance >= 0; distance--)
        {
            var middle = (int)MathF.Round(position);
            DrawCover(canvas, middle - distance);
            if (distance > 0) DrawCover(canvas, middle + distance);
        }

        DrawTitle(canvas);
        DrawLabel(canvas, shelf.Name, 90, 72, 52, Cream, Paint.Align.Left!);
        DrawLabel(canvas, $"{selected + 1} / {shelf.Games.Count}", 1830, 72, 44, LightBlue, Paint.Align.Right!);
        DrawHints(canvas);
        canvas.Restore();
    }

    void MoveCovers()
    {
        var now = Android.OS.SystemClock.UptimeMillis();
        var elapsed = lastFrame == 0 ? 16 : Math.Min(now - lastFrame, 50);
        lastFrame = now;
        var rest = selected - position;
        if (MathF.Abs(rest) < .004f) { position = selected; return; }
        position += rest * (1 - MathF.Exp(-elapsed / 70f));
        PostInvalidateOnAnimation();
    }

    void DrawCover(Canvas canvas, int index)
    {
        if (index < 0 || index >= shelf.Games.Count) return;
        var side = index - position;
        var distance = MathF.Abs(side);
        if (distance >= Steps.Length - 1) return;
        var step = (int)distance;
        var part = distance - step;
        float Mix(float a, float b) => a + (b - a) * part;
        var (from, to) = (Steps[step], Steps[step + 1]);
        var centerX = ScreenWidth / 2 + MathF.Sign(side) * Mix(from.Offset, to.Offset);
        var scale = Mix(from.Scale, to.Scale);
        var light = Mix(from.Light, to.Light);

        covers.TryGetValue(index, out var cover);
        float width = CoverWidth, height = CoverHeight;
        if (cover != null)
        {
            var fit = Math.Min(CoverWidth / cover.Width, CoverHeight / cover.Height);
            width = cover.Width * fit;
            height = cover.Height * fit;
        }
        width *= scale;
        height *= scale;
        target.Set(centerX - width / 2, CoverCenterY - height / 2, centerX + width / 2, CoverCenterY + height / 2);

        if (cover != null)
        {
            picturePaint.SetColorFilter(lights[(int)(light * 16)]);
            source.Set(0, 0, cover.Width, cover.Height);
            canvas.DrawBitmap(cover, source, target, picturePaint);
        }
        else
        {
            shapePaint.SetStyle(Paint.Style.Fill);
            shapePaint.Color = Color.Argb(210, 12, 23, 43);
            canvas.DrawRect(target, shapePaint);
            if (covers.ContainsKey(index)) DrawLabel(canvas, "?", centerX, CoverCenterY + 60 * scale, 180 * scale, LightBlue, Paint.Align.Center!);
        }

        var glow = 1 - distance * 2;
        if (glow <= 0) return;
        shapePaint.SetStyle(Paint.Style.Stroke);
        target.Inset(-6, -6);
        foreach (var (stroke, alpha) in new[] { (34f, 40), (20f, 70), (8f, 255) })
        {
            shapePaint.StrokeWidth = stroke;
            shapePaint.Color = Color.Argb((int)(alpha * glow), Cyan.R, Cyan.G, Cyan.B);
            canvas.DrawRoundRect(target, 8, 8, shapePaint);
        }
    }

    void DrawTitle(Canvas canvas)
    {
        var game = CurrentGame;
        if (game.Subtitle.Length == 0) DrawTitleLine(canvas, game.Title, 952, 104);
        else
        {
            DrawTitleLine(canvas, game.Title, 914, 84);
            DrawTitleLine(canvas, game.Subtitle, 978, 48);
        }
    }

    void DrawTitleLine(Canvas canvas, string text, float baseline, float size)
    {
        titlePaint.TextSize = size;
        var width = titlePaint.MeasureText(text);
        if (width > 1740) titlePaint.TextSize = size *= 1740 / width;
        var border = Math.Max(6, size * .13f);

        titlePaint.SetShader(null);
        titlePaint.SetStyle(Paint.Style.Stroke);
        titlePaint.StrokeJoin = Paint.Join.Round;
        titlePaint.StrokeWidth = border;
        titlePaint.Color = Color.Black;
        canvas.DrawText(text, ScreenWidth / 2, baseline + size * .07f, titlePaint);
        titlePaint.Color = Outline;
        canvas.DrawText(text, ScreenWidth / 2, baseline, titlePaint);

        using var gold = new LinearGradient(0, baseline - size * .75f, 0, baseline,
            new int[] { Color.Rgb(255, 243, 184), Color.Rgb(255, 200, 74), Color.Rgb(255, 122, 31) }, new[] { 0f, .5f, 1f }, Shader.TileMode.Clamp!);
        titlePaint.SetStyle(Paint.Style.Fill);
        titlePaint.Color = Color.White;
        titlePaint.SetShader(gold);
        canvas.DrawText(text, ScreenWidth / 2, baseline, titlePaint);
        titlePaint.SetShader(null);
    }

    void DrawLabel(Canvas canvas, string text, float x, float baseline, float size, Color color, Paint.Align align)
    {
        labelPaint.TextAlign = align;
        labelPaint.TextSize = size;
        labelPaint.Color = Color.Black;
        canvas.DrawText(text, x + 3, baseline + 3, labelPaint);
        labelPaint.Color = color;
        canvas.DrawText(text, x, baseline, labelPaint);
    }

    void DrawHints(Canvas canvas)
    {
        var hints = new List<(string[] Keys, string Text)> { (["A"], "Грати"), (["B"], "Назад") };
        if (hasOtherConsoles) hints.Add((["L", "R"], "Консоль"));
        const float size = 38, key = 48, gap = 12, space = 52, baseline = 1044;
        labelPaint.TextSize = size;
        var total = hints.Sum(h => h.Keys.Length * (key + gap) + labelPaint.MeasureText(h.Text)) + space * (hints.Count - 1);
        var x = (ScreenWidth - total) / 2;
        foreach (var (keys, text) in hints)
        {
            foreach (var name in keys)
            {
                shapePaint.SetStyle(Paint.Style.Fill);
                shapePaint.Color = Cream;
                canvas.DrawCircle(x + key / 2, baseline - 13, key / 2, shapePaint);
                labelPaint.TextAlign = Paint.Align.Center!;
                labelPaint.TextSize = size;
                labelPaint.Color = Color.Rgb(12, 23, 43);
                canvas.DrawText(name, x + key / 2, baseline, labelPaint);
                x += key + gap;
            }
            DrawLabel(canvas, text, x, baseline, size, Cream, Paint.Align.Left!);
            x += labelPaint.MeasureText(text) + space;
        }
    }
}
