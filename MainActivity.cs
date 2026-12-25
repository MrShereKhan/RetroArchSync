using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using SMBLibrary;
using SMBLibrary.Client;
using System.Net;

namespace RetroArchSync;

[Activity(Label = "RetroArch Sync", MainLauncher = true, Exported = true)]
[IntentFilter(new[] { Intent.ActionMain }, Categories = new[] { "android.intent.category.LEANBACK_LAUNCHER" })]
public class MainActivity : Activity
{
    const int ConfigFolderRequest = 43;
    const string ConfigPath = "/storage/emulated/0/RetroArch/config/RetroArch-master.cfg";
    const string DefaultHost = "";
    const string DefaultShare = "";
    const string DefaultUsername = "";
    const string DefaultPassword = "";
    EditText host = null!, share = null!, username = null!, password = null!, remotePath = null!;
    TextView status = null!;
    FrameLayout testButton = null!, saveButton = null!;
    View? preferredFocus;
    readonly List<PixelMenuButton> mainControls = new();
    static readonly string[] HomeTitles = { "Запустити", "Тестовий конфіг", "Копіювати ROM-и", "Ресурси RetroArch", "Налаштування SMB" };
    static readonly string[] HomeSubtitles = { "Звичайний запуск", "Синхронізація та запуск", "Ігри зі SMB", "Шейдери й оверлеї" };
    int menuTitleSize, menuSubtitleSize;
    readonly string[] homeBackgrounds =
    {
        "Backgrounds/16x9/00-home-background.png", "Backgrounds/16x9/01-orbital-station.png",
        "Backgrounds/16x9/02-underwater-city.png", "Backgrounds/16x9/03-floating-islands.png",
        "Backgrounds/16x9/04-canyon-library.png", "Backgrounds/16x9/05-alien-night-market.png",
        "Backgrounds/16x9/06-crystal-sea.png", "Backgrounds/16x9/07-desert-clock-city.png",
        "Backgrounds/16x9/08-orbit-greenhouse.png", "Backgrounds/16x9/09-upward-waterfall.png",
        "Backgrounds/16x9/10-aurora-wasteland.png", "Backgrounds/16x9/11-lantern-tree.png",
        "Backgrounds/16x9/12-moon-train.png", "Backgrounds/16x9/13-europa-greenhouse.png",
        "Backgrounds/16x9/14-salt-windmills.png", "Backgrounds/16x9/15-mask-valley.png"
    };
    int activeControl;
    int lastColumn;
    bool downChangedBackground;
    bool upChangedBackground;
    int backgroundIndex;
    Android.Media.ToneGenerator? tone;
    Android.Graphics.Bitmap? currentBackgroundBitmap;
    Android.Graphics.Bitmap? pendingBackgroundBitmap;
    Android.Graphics.Bitmap? menuBlurBitmap;
    bool settingsVisible;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        ActionBar?.Hide();
        Window?.SetFlags(WindowManagerFlags.KeepScreenOn, WindowManagerFlags.KeepScreenOn);
        try { tone = new Android.Media.ToneGenerator(Android.Media.Stream.Music, 48); } catch { }
        BuildHome();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != ConfigFolderRequest) return;
        if (resultCode != Result.Ok || data?.Data == null) return;
        try
        {
            var flags = data.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
            ContentResolver!.TakePersistableUriPermission(data.Data, flags);
            GetSharedPreferences("settings", FileCreationMode.Private)!.Edit()!
                .PutString("configFolderUri", data.Data.ToString())
                .Apply();
            _ = SyncAndLaunch();
        }
        catch (Exception ex)
        {
            Toast.MakeText(this, "Не вдалося зберегти доступ до папки: " + ex.Message, ToastLength.Long)?.Show();
        }
    }

    public override void OnWindowFocusChanged(bool hasWindowFocus)
    {
        base.OnWindowFocusChanged(hasWindowFocus);
        if (hasWindowFocus && preferredFocus != null)
            preferredFocus.PostDelayed(() => preferredFocus?.RequestFocus(), 250);
    }

    protected override void OnResume()
    {
        base.OnResume();
        preferredFocus?.PostDelayed(() => preferredFocus?.RequestFocus(), 500);
    }

    protected override void OnPause()
    {
        base.OnPause();
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (!settingsVisible && mainControls.Count == 5 && e?.KeyCode == Keycode.DpadUp)
        {
            if (e.Action == KeyEventActions.Down)
            {
                if (e.RepeatCount == 0) upChangedBackground = false;
                else if (!upChangedBackground)
                {
                    upChangedBackground = true;
                    CycleHomeBackground(-1);
                }
                return true;
            }
            if (e.Action == KeyEventActions.Up)
            {
                if (!upChangedBackground && !e.IsCanceled)
                    SelectMainControl(activeControl switch { 2 => 0, 3 => 1, 4 => 2 + lastColumn, _ => activeControl }, true);
                return true;
            }
        }

        if (!settingsVisible && mainControls.Count == 5 && e?.KeyCode == Keycode.DpadDown)
        {
            if (e.Action == KeyEventActions.Down)
            {
                if (e.RepeatCount == 0) downChangedBackground = false;
                else if (!downChangedBackground)
                {
                    downChangedBackground = true;
                    CycleHomeBackground(1);
                }
                return true;
            }
            if (e.Action == KeyEventActions.Up)
            {
                if (!downChangedBackground && !e.IsCanceled)
                    SelectMainControl(activeControl switch { 0 => 2, 1 => 3, 2 or 3 => 4, _ => activeControl }, true);
                return true;
            }
        }

        if (!settingsVisible && e?.Action == KeyEventActions.Down)
        {
            if (e.KeyCode is Keycode.PageUp or Keycode.ButtonL1)
            {
                if (e.RepeatCount == 0) CycleHomeBackground(-1);
                return true;
            }
            if (e.KeyCode is Keycode.PageDown or Keycode.ButtonR1)
            {
                if (e.RepeatCount == 0) CycleHomeBackground(1);
                return true;
            }
        }

        if (!settingsVisible && mainControls.Count == 5 && e?.Action == KeyEventActions.Down)
        {
            int next = activeControl;
            switch (e.KeyCode)
            {
                case Keycode.DpadLeft: next = activeControl switch { 1 => 0, 3 => 2, _ => activeControl }; break;
                case Keycode.DpadRight: next = activeControl switch { 0 => 1, 2 => 3, _ => activeControl }; break;
                case Keycode.DpadUp: next = activeControl switch { 2 => 0, 3 => 1, 4 => 2 + lastColumn, _ => activeControl }; break;
                case Keycode.DpadDown: next = activeControl switch { 0 => 2, 1 => 3, 2 or 3 => 4, _ => activeControl }; break;
                case Keycode.DpadCenter:
                case Keycode.Enter:
                case Keycode.NumpadEnter:
                    if (e.RepeatCount == 0) mainControls[activeControl].PerformClick();
                    return true;
                default: return base.DispatchKeyEvent(e);
            }
            SelectMainControl(next, true);
            return true;
        }
        return base.DispatchKeyEvent(e);
    }

    protected override void OnDestroy()
    {
        currentBackgroundBitmap?.Recycle();
        currentBackgroundBitmap = null;
        tone?.Release();
        tone = null;
        base.OnDestroy();
    }

    void BuildHome()
    {
        settingsVisible = false;
        mainControls.Clear();
        var root = NewLayeredScreen(homeBackgrounds[backgroundIndex]);
        menuBlurBitmap = pendingBackgroundBitmap == null ? null : MenuBackdrop.CreateBlurred(pendingBackgroundBitmap);
        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var textWidth = (int)(screenWidth * .28f);
        menuTitleSize = PixelTextView.FitMenuSize(this, HomeTitles, (int)(screenWidth * .043f), textWidth, (int)(screenWidth * .05f));
        menuSubtitleSize = PixelTextView.FitMenuSize(this, HomeSubtitles, (int)(screenWidth * .026f), textWidth, (int)(screenWidth * .033f));
        AddMenuButton(root, HomeTitles[0], Resource.Drawable.ic_menu_launch, .055f, .225f, .435f, .225f, () => LaunchRetroArch(false), subtitle: HomeSubtitles[0]);
        AddMenuButton(root, HomeTitles[1], Resource.Drawable.ic_menu_config, .51f, .225f, .435f, .225f, () => _ = SyncAndLaunch(), subtitle: HomeSubtitles[1]);
        AddMenuButton(root, HomeTitles[2], Resource.Drawable.ic_menu_roms, .055f, .47f, .435f, .225f, () => NotImplemented("Копіювання ROM-ів ще не реалізовано."), subtitle: HomeSubtitles[2]);
        AddMenuButton(root, HomeTitles[3], Resource.Drawable.ic_menu_resources, .51f, .47f, .435f, .225f, () => NotImplemented("Копіювання ресурсів ще не реалізовано."), subtitle: HomeSubtitles[3]);
        AddMenuButton(root, HomeTitles[4], Resource.Drawable.ic_menu_smb, .30f, .72f, .40f, .105f, () => BuildSmbSettings(), compact: true);
        preferredFocus = mainControls[Math.Clamp(activeControl, 0, mainControls.Count - 1)];
        ShowLayeredScreen(root);
        preferredFocus.Post(() => preferredFocus?.RequestFocus());
    }

    void AddMenuButton(FrameLayout root, string description, int iconResource, float x, float y, float width, float height, Action action, bool compact = false, string? subtitle = null)
    {
        var button = new PixelMenuButton(this, iconResource, compact, description, subtitle, menuTitleSize, menuSubtitleSize, menuBlurBitmap, x, y, width, height) { Focusable = true, Clickable = true, ContentDescription = description };
        var index = mainControls.Count;
        mainControls.Add(button);
        button.FocusChange += (_, e) =>
        {
            if (!e.HasFocus) return;
            activeControl = index;
            if (index < 4) lastColumn = index % 2;
            PlayTone(Android.Media.Tone.PropBeep, 45);
        };
        button.Click += (_, _) => { PlayTone(Android.Media.Tone.PropBeep2, 65); action(); };
        Place(root, button, x, y, width, height);
    }

    void CycleHomeBackground(int direction)
    {
        backgroundIndex = (backgroundIndex + direction + homeBackgrounds.Length) % homeBackgrounds.Length;
        if (mainControls.Count == 5) BuildHome();
        else ShowLayeredScreen(NewLayeredScreen(homeBackgrounds[backgroundIndex]));
    }

    FrameLayout NewLayeredScreen(string backgroundAsset)
    {
        var root = new FrameLayout(this) { Focusable = false, FocusableInTouchMode = false, DescendantFocusability = DescendantFocusability.AfterDescendants };
        var background = new ImageView(this) { ImportantForAccessibility = ImportantForAccessibility.No };
        using (var stream = Assets!.Open(backgroundAsset))
            pendingBackgroundBitmap = Android.Graphics.BitmapFactory.DecodeStream(stream) ?? throw new InvalidOperationException($"Не вдалося відкрити фон {backgroundAsset}.");
        background.SetImageBitmap(pendingBackgroundBitmap);
        background.SetScaleType(ImageView.ScaleType.FitXy);
        root.AddView(background, new FrameLayout.LayoutParams(-1, -1));
        root.LayoutChange += (_, e) =>
        {
            if (e.Right > e.Left && e.Bottom > e.Top)
                background.LayoutParameters = new FrameLayout.LayoutParams(e.Right - e.Left, e.Bottom - e.Top);
        };
        return root;
    }

    void ShowLayeredScreen(View root)
    {
        var previous = currentBackgroundBitmap;
        SetContentView(root);
        currentBackgroundBitmap = pendingBackgroundBitmap;
        pendingBackgroundBitmap = null;
        if (previous != null && !ReferenceEquals(previous, currentBackgroundBitmap)) previous.Recycle();
    }

    void AddDog(FrameLayout root, float x, float y, float width, float height, int asset = Resource.Drawable.duck_hound_reference)
    {
        var dog = new ImageView(this) { ContentDescription = "Піксельна собака з качкою" };
        dog.SetImageResource(asset);
        dog.SetScaleType(ImageView.ScaleType.FitCenter);
        Place(root, dog, x, y, width, height);
    }

    void BuildSmbSettings(string? message = null)
    {
        settingsVisible = true;
        var prefs = GetSharedPreferences("settings", FileCreationMode.Private)!;
        var root = NewLayeredScreen(homeBackgrounds[backgroundIndex]);
        AddDog(root, .80f, .015f, .16f, .20f);

        var panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetPadding(Dp(22), Dp(16), Dp(22), Dp(14));
        panel.Background = PixelPanel(Android.Graphics.Color.Rgb(8, 22, 54), Android.Graphics.Color.Rgb(99, 147, 235));
        var title = new TextView(this) { Text = "НАЛАШТУВАННЯ SMB", TextSize = 22 };
        title.SetTextColor(Android.Graphics.Color.White);
        title.SetTypeface(Android.Graphics.Typeface.Create("monospace", Android.Graphics.TypefaceStyle.Bold), Android.Graphics.TypefaceStyle.Bold);
        panel.AddView(title, new LinearLayout.LayoutParams(-1, Dp(38)));

        host = AddField(panel, "IP СЕРВЕРА", prefs.GetString("host", DefaultHost)!, InputTypes.ClassText);
        share = AddField(panel, "SMB-РЕСУРС", prefs.GetString("share", DefaultShare)!, InputTypes.ClassText);
        username = AddField(panel, "КОРИСТУВАЧ", prefs.GetString("username", DefaultUsername)!, InputTypes.ClassText);
        password = AddField(panel, "ПАРОЛЬ", prefs.GetString("password", DefaultPassword)!, InputTypes.ClassText | InputTypes.TextVariationPassword);
        remotePath = AddField(panel, "ФАЙЛ ТЕСТОВОГО КОНФІГУ", prefs.GetString("path", "Configs/RetroArch-master.cfg")!, InputTypes.ClassText);
        var port = new TextView(this) { Text = "ПОРТ SMB: 445", TextSize = 13 };
        port.SetTextColor(Muted);
        panel.AddView(port, new LinearLayout.LayoutParams(-1, Dp(25)));
        Place(root, panel, .09f, .205f, .82f, .545f);

        var back = new FrameLayout(this) { Focusable = true, Clickable = true, ContentDescription = "Назад" };
        var backImage = new ImageView(this); backImage.SetImageResource(Resource.Drawable.btn_back); backImage.SetScaleType(ImageView.ScaleType.FitXy);
        back.AddView(backImage, new FrameLayout.LayoutParams(-1, -1));
        SetFocusFrame(back);
        back.Click += (_, _) => { PlayTone(Android.Media.Tone.PropBeep2, 65); SaveSettings(false); BuildHome(); };
        Place(root, back, .035f, .035f, .075f, .075f);

        testButton = AddImageAction(root, Resource.Drawable.btn_smb_test, "Перевірити SMB-з’єднання", .115f, .755f, .45f, .10f,
            () => _ = TestConnection());
        saveButton = AddImageAction(root, Resource.Drawable.btn_smb_save, "Зберегти SMB-параметри", .585f, .755f, .31f, .10f,
            () => { SaveSettings(false); status.Text = "Параметри збережено."; PlayTone(Android.Media.Tone.PropAck, 100); });
        status = MakeStatusPlaque(message ?? "ПЕРЕВІРКУ ЩЕ НЕ ВИКОНУВАЛИ");
        Place(root, status, .11f, .875f, .78f, .07f);

        preferredFocus = host;
        ShowLayeredScreen(root);
    }

    FrameLayout AddImageAction(FrameLayout root, int imageResource, string description,
        float x, float y, float width, float height, Action action)
    {
        var layer = new FrameLayout(this) { Focusable = true, FocusableInTouchMode = true, Clickable = true, ContentDescription = description };
        layer.Id = View.GenerateViewId();
        var image = new ImageView(this) { ImportantForAccessibility = ImportantForAccessibility.No };
        image.SetImageResource(imageResource); image.SetScaleType(ImageView.ScaleType.FitXy);
        layer.AddView(image, new FrameLayout.LayoutParams(-1, -1));
        var focusFrame = SetFocusFrame(layer);
        layer.FocusChange += (_, e) => { if (e.HasFocus) PlayTone(Android.Media.Tone.PropBeep, 45); };
        layer.Click += (_, _) => { PlayTone(Android.Media.Tone.PropBeep2, 65); action(); };
        Place(root, layer, x, y, width, height);
        return layer;
    }

    PixelFocusFrame SetFocusFrame(FrameLayout view)
    {
        var frame = new PixelFocusFrame(this, Cyan, Dp(5), Dp(17)) { Visibility = ViewStates.Invisible };
        view.AddView(frame, new FrameLayout.LayoutParams(-1, -1));
        view.FocusChange += (_, e) => frame.Visibility = e.HasFocus ? ViewStates.Visible : ViewStates.Invisible;
        return frame;
    }

    void SelectMainControl(int index, bool playSound)
    {
        if (mainControls.Count != 5) return;
        if (index == activeControl && mainControls[index].HasFocus) return;
        mainControls[index].RequestFocus();
    }

    static void LinkFocus(View view, View? left = null, View? right = null, View? up = null, View? down = null)
    {
        if (view.Id == View.NoId) view.Id = View.GenerateViewId();
        if (left != null) view.NextFocusLeftId = left.Id;
        if (right != null) view.NextFocusRightId = right.Id;
        if (up != null) view.NextFocusUpId = up.Id;
        if (down != null) view.NextFocusDownId = down.Id;
    }

    sealed class PixelFocusFrame : View
    {
        readonly Android.Graphics.Paint paint;
        readonly float bevel;
        public PixelFocusFrame(Context context, Android.Graphics.Color color, int stroke, int bevel) : base(context)
        {
            this.bevel = bevel;
            paint = new Android.Graphics.Paint { Color = color, AntiAlias = false, StrokeWidth = stroke, StrokeJoin = Android.Graphics.Paint.Join.Miter };
            paint.SetStyle(Android.Graphics.Paint.Style.Stroke);
            ImportantForAccessibility = ImportantForAccessibility.No;
        }
        protected override void OnDraw(Android.Graphics.Canvas? canvas)
        {
            base.OnDraw(canvas);
            if (canvas == null) return;
            var half = paint.StrokeWidth / 2f;
            var c = Math.Min(bevel, Math.Min(Width, Height) / 4f);
            var path = new Android.Graphics.Path();
            path.MoveTo(half, c); path.LineTo(c, half); path.LineTo(Width - c, half); path.LineTo(Width - half, c);
            path.LineTo(Width - half, Height - c); path.LineTo(Width - c, Height - half); path.LineTo(c, Height - half);
            path.LineTo(half, Height - c); path.Close();
            canvas.DrawPath(path, paint);
        }
    }

    EditText AddField(LinearLayout parent, string label, string value, InputTypes inputType)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var name = new TextView(this) { Text = label, TextSize = 12 };
        name.SetTextColor(Muted);
        name.SetTypeface(Android.Graphics.Typeface.Create("monospace", Android.Graphics.TypefaceStyle.Bold), Android.Graphics.TypefaceStyle.Bold);
        row.AddView(name, new LinearLayout.LayoutParams(Dp(175), -2));
        var edit = new EditText(this) { Text = value, InputType = inputType, TextSize = 15 };
        edit.SetSingleLine(true);
        edit.SetTextColor(Android.Graphics.Color.White);
        edit.SetPadding(Dp(10), 0, Dp(10), 0);
        edit.SetTypeface(Android.Graphics.Typeface.Create("monospace", Android.Graphics.TypefaceStyle.Normal), Android.Graphics.TypefaceStyle.Normal);
        edit.Background = PixelPanel(Android.Graphics.Color.Rgb(31, 51, 96), Android.Graphics.Color.Rgb(94, 132, 206));
        if ((inputType & InputTypes.TextVariationPassword) == InputTypes.TextVariationPassword)
            edit.TransformationMethod = Android.Text.Method.PasswordTransformationMethod.Instance;
        edit.FocusChange += (_, e) =>
        {
            edit.Background = PixelPanel(Android.Graphics.Color.Rgb(31, 51, 96), e.HasFocus ? Cyan : Android.Graphics.Color.Rgb(94, 132, 206));
            if (e.HasFocus) PlayTone(Android.Media.Tone.PropBeep, 45);
        };
        row.AddView(edit, new LinearLayout.LayoutParams(0, Dp(42), 1));
        var lp = new LinearLayout.LayoutParams(-1, Dp(48));
        parent.AddView(row, lp);
        return edit;
    }

    GradientDrawable PixelPanel(Android.Graphics.Color fill, Android.Graphics.Color stroke)
    {
        var shape = new GradientDrawable();
        shape.SetColor(fill);
        shape.SetCornerRadius(0);
        shape.SetStroke(Dp(2), stroke);
        return shape;
    }

    TextView MakeStatusPlaque(string text)
    {
        var plaque = new TextView(this) { Text = text, TextSize = 13, Gravity = GravityFlags.Center };
        plaque.SetSingleLine(true);
        plaque.SetTextColor(Android.Graphics.Color.White);
        plaque.SetTypeface(Android.Graphics.Typeface.Create("monospace", Android.Graphics.TypefaceStyle.Bold), Android.Graphics.TypefaceStyle.Bold);
        plaque.SetPadding(Dp(10), Dp(4), Dp(10), Dp(4));
        plaque.Background = PixelPanel(Android.Graphics.Color.Rgb(8, 22, 54), Android.Graphics.Color.Rgb(238, 224, 185));
        return plaque;
    }

    void Place(FrameLayout root, View child, float x, float y, float width, float height)
    {
        root.AddView(child);
        root.LayoutChange += (_, e) =>
        {
            var w = e.Right - e.Left; var h = e.Bottom - e.Top;
            if (w <= 0 || h <= 0) return;
            var lp = new FrameLayout.LayoutParams((int)(w * width), (int)(h * height));
            lp.LeftMargin = (int)(w * x); lp.TopMargin = (int)(h * y);
            child.LayoutParameters = lp;
        };
    }

    int Dp(int value) => (int)(value * Resources!.DisplayMetrics!.Density + 0.5f);

    Android.Graphics.Color Cyan => Android.Graphics.Color.Rgb(35, 235, 218);
    Android.Graphics.Color Muted => Android.Graphics.Color.Rgb(175, 198, 228);

    void PlayTone(Android.Media.Tone toneType, int durationMs)
    {
        try { tone?.StartTone(toneType, durationMs); } catch { }
    }

    void NotImplemented(string message)
    {
        PlayTone(Android.Media.Tone.PropNack, 90);
        Toast.MakeText(this, message, ToastLength.Short)?.Show();
    }

    void SaveSettings(bool showStatus)
    {
        if (host == null || share == null || username == null || password == null || remotePath == null) return;
        GetSharedPreferences("settings", FileCreationMode.Private)!.Edit()!
            .PutString("host", host.Text?.Trim() ?? "")
            .PutString("share", share.Text?.Trim() ?? "")
            .PutString("username", username.Text?.Trim() ?? "")
            .PutString("password", password.Text ?? "")
            .PutString("path", remotePath.Text?.Trim().Replace('\\', '/').TrimStart('/') ?? "")
            .Apply();
        if (showStatus && status != null) status.Text = "Параметри збережено.";
    }

    async Task TestConnection()
    {
        SaveSettings(false);
        var h = host.Text!.Trim(); var s = share.Text!.Trim();
        var u = username.Text!.Trim(); var pw = password.Text ?? "";
        if (!IPAddress.TryParse(h, out _)) { status.Text = "Вкажи коректну IP-адресу."; return; }
        if (string.IsNullOrWhiteSpace(s)) { status.Text = "Вкажи SMB-ресурс."; return; }
        testButton.Enabled = false; saveButton.Enabled = false;
        status.Text = "ПЕРЕВІРЯЮ SMB…";
        try
        {
            var result = await Task.Run(() => ProbeSmb(h, s, u, pw));
            status.Text = result == NTStatus.STATUS_SUCCESS ? "SMB ДОСТУПНИЙ: СЕРВЕР І РЕСУРС ПЕРЕВІРЕНО" : "ПОМИЛКА SMB: " + result;
            PlayTone(result == NTStatus.STATUS_SUCCESS ? Android.Media.Tone.PropAck : Android.Media.Tone.PropNack, 100);
        }
        catch (Exception ex) { status.Text = "ПОМИЛКА SMB: " + ex.Message; PlayTone(Android.Media.Tone.PropNack, 100); }
        finally { testButton.Enabled = true; saveButton.Enabled = true; }
    }

    void LaunchRetroArch(bool useConfig)
    {
        try
        {
            var intent = new Intent();
            intent.SetClassName("com.retroarch", "com.retroarch.browser.retroactivity.RetroActivityFuture");
            if (useConfig) intent.PutExtra("CONFIGFILE", ConfigPath);
            intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
            StartActivity(intent);
        }
        catch (Exception ex) { Toast.MakeText(this, "Не вдалося запустити RetroArch: " + ex.Message, ToastLength.Long)?.Show(); }
    }

    async Task SyncAndLaunch()
    {
        var prefs = GetSharedPreferences("settings", FileCreationMode.Private)!;
        var h = prefs.GetString("host", DefaultHost)!;
        var s = prefs.GetString("share", DefaultShare)!;
        var p = prefs.GetString("path", "Configs/RetroArch-master.cfg")!;
        var u = prefs.GetString("username", DefaultUsername)!;
        var pw = prefs.GetString("password", DefaultPassword)!;
        var configFolder = prefs.GetString("configFolderUri", null);
        if (string.IsNullOrWhiteSpace(configFolder))
        {
            var pick = new Intent(Intent.ActionOpenDocumentTree);
            pick.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission);
            StartActivityForResult(pick, ConfigFolderRequest);
            Toast.MakeText(this, "Вибери папку RetroArch/config. Це потрібно один раз.", ToastLength.Long)?.Show();
            return;
        }
        try
        {
            if (!IPAddress.TryParse(h, out _)) throw new Exception("Перевір IP у налаштуваннях SMB.");
            var bytes = await Task.Run(() => DownloadSmb(h, s, p, u, pw));
            WriteConfigToSelectedFolder(Android.Net.Uri.Parse(configFolder), bytes, "RetroArch-master.cfg");
            Toast.MakeText(this, $"Конфіг синхронізовано ({bytes.Length:N0} байт).", ToastLength.Short)?.Show();
            LaunchRetroArch(true);
        }
        catch (Exception ex) { Toast.MakeText(this, "Не вдалося синхронізувати: " + ex.Message, ToastLength.Long)?.Show(); }
    }

    void WriteConfigToSelectedFolder(Android.Net.Uri treeUri, byte[] bytes, string fileName)
    {
        var treeId = Android.Provider.DocumentsContract.GetTreeDocumentId(treeUri);
        var childrenUri = Android.Provider.DocumentsContract.BuildChildDocumentsUriUsingTree(treeUri, treeId);
        Android.Net.Uri? fileUri = null;
        using (var cursor = ContentResolver!.Query(childrenUri,
            new[] { Android.Provider.DocumentsContract.Document.ColumnDocumentId, Android.Provider.DocumentsContract.Document.ColumnDisplayName },
            null, null, null))
        {
            if (cursor != null)
            {
                var idColumn = cursor.GetColumnIndex(Android.Provider.DocumentsContract.Document.ColumnDocumentId);
                var nameColumn = cursor.GetColumnIndex(Android.Provider.DocumentsContract.Document.ColumnDisplayName);
                while (cursor.MoveToNext())
                {
                    if (nameColumn >= 0 && string.Equals(cursor.GetString(nameColumn), fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        fileUri = Android.Provider.DocumentsContract.BuildDocumentUriUsingTree(treeUri, cursor.GetString(idColumn)!);
                        break;
                    }
                }
            }
        }
        if (fileUri == null)
        {
            var parent = Android.Provider.DocumentsContract.BuildDocumentUriUsingTree(treeUri, treeId);
            fileUri = Android.Provider.DocumentsContract.CreateDocument(ContentResolver, parent, "application/octet-stream", fileName);
        }
        if (fileUri == null) throw new Exception("Не вдалося створити конфіг у вибраній папці.");
        using var stream = ContentResolver!.OpenOutputStream(fileUri, "wt") ?? throw new Exception("Android не відкрив файл конфіга для запису.");
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

    static NTStatus ProbeSmb(string host, string shareName, string username, string password)
    {
        var client = new SMB2Client();
        if (!client.Connect(IPAddress.Parse(host), SMBTransportType.DirectTCPTransport)) throw new Exception("Не вдалося підключитися до сервера SMB (порт 445).");
        try
        {
            var login = client.Login("", username, password);
            if (login != NTStatus.STATUS_SUCCESS) throw new Exception("SMB відхилив логін або пароль: " + login);
            var store = client.TreeConnect(shareName, out var treeStatus);
            if (treeStatus == NTStatus.STATUS_SUCCESS) store.Disconnect();
            return treeStatus;
        }
        finally { client.Logoff(); client.Disconnect(); }
    }

    static byte[] DownloadSmb(string host, string share, string path, string username, string password)
    {
        var client = new SMB2Client();
        if (!client.Connect(IPAddress.Parse(host), SMBTransportType.DirectTCPTransport)) throw new Exception("Не вдалося підключитися до сервера SMB (порт 445).");
        try
        {
            var login = client.Login("", username, password);
            if (login != NTStatus.STATUS_SUCCESS) throw new Exception("SMB відхилив логін або пароль: " + login);
            var store = client.TreeConnect(share, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS) throw new Exception("Не відкрився SMB-ресурс: " + treeStatus);
            try
            {
                var normalizedPath = path.Replace('/', '\\');
                var open = store.CreateFile(out var handle, out _, normalizedPath, AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE,
                    SMBLibrary.FileAttributes.Normal, ShareAccess.Read, CreateDisposition.FILE_OPEN,
                    CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                if (open != NTStatus.STATUS_SUCCESS) throw new Exception("Не знайдено файл конфіга: " + open);
                try
                {
                    using var output = new MemoryStream(); long offset = 0;
                    while (true)
                    {
                        var read = store.ReadFile(out var chunk, handle, offset, (int)client.MaxReadSize);
                        if (read == NTStatus.STATUS_END_OF_FILE || chunk.Length == 0) break;
                        if (read != NTStatus.STATUS_SUCCESS) throw new Exception("Помилка читання SMB: " + read);
                        output.Write(chunk, 0, chunk.Length); offset += chunk.Length;
                        if (output.Length > 8 * 1024 * 1024) throw new Exception("Файл конфіга завеликий (понад 8 МБ).");
                    }
                    if (output.Length == 0) throw new Exception("Файл конфіга порожній.");
                    return output.ToArray();
                }
                finally { store.CloseFile(handle); }
            }
            finally { store.Disconnect(); }
        }
        finally { client.Logoff(); client.Disconnect(); }
    }

    public override void OnBackPressed()
    {
        if (settingsVisible) { SaveSettings(false); BuildHome(); }
        else base.OnBackPressed();
    }
}
