using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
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
    TextView host = null!, share = null!, username = null!, password = null!, remotePath = null!;
    FrameLayout? settingsRoot, editingOverlay;
    EditText? fieldEditor;
    TextView? editingSource;
    TextView status = null!;
    TextView? homeStatus;
    string smbStatusText = "Заповни налаштування SMB для перевірки доступу.";
    bool? smbStatusAvailable;
    int smbCheckVersion;
    SmbConnection? checkingConnection;
    sealed record SmbConnection(string Host, string Share, string Username, string Password, string Path)
    {
        public bool Complete => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(Share)
            && !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(Password) && !string.IsNullOrWhiteSpace(Path);
    }
    FrameLayout testButton = null!;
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
        backgroundIndex = Math.Clamp(GetSharedPreferences("settings", FileCreationMode.Private)!.GetInt("backgroundIndex", 0), 0, homeBackgrounds.Length - 1);
        try { tone = new Android.Media.ToneGenerator(Android.Media.Stream.Music, 48); } catch { }
        BuildHome();
        _ = CheckSmbAccess();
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
        if (settingsVisible && editingOverlay == null && e?.KeyCode is Keycode.DpadCenter or Keycode.Enter or Keycode.NumpadEnter
            && CurrentFocus is TextView focused && (focused == host || focused == share || focused == username || focused == password || focused == remotePath))
        {
            if (e.Action == KeyEventActions.Down && e.RepeatCount == 0) focused.PerformClick();
            return true;
        }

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
        settingsRoot = null;
        status = null!;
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
        homeStatus = CreateSmbStatusView();
        Place(root, homeStatus, .09f, .87f, .82f, .075f);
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
        GetSharedPreferences("settings", FileCreationMode.Private)!.Edit()!.PutInt("backgroundIndex", backgroundIndex).Apply();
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

    void BuildSmbSettings(string? message = null)
    {
        settingsVisible = true;
        homeStatus = null;
        var prefs = GetSharedPreferences("settings", FileCreationMode.Private)!;
        var root = NewLayeredScreen(homeBackgrounds[backgroundIndex]);
        settingsRoot = root;
        var blur = pendingBackgroundBitmap == null ? null : MenuBackdrop.CreateBlurred(pendingBackgroundBitmap);
        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var panel = new FrameLayout(this);
        panel.AddView(new PixelMenuButton.ButtonSurface(this, blur, .09f, .17f, .82f, .56f), new FrameLayout.LayoutParams(-1, -1));
        var form = new LinearLayout(this) { Orientation = Orientation.Vertical };
        form.SetPadding((int)(screenWidth * .018f), (int)(screenWidth * .012f), (int)(screenWidth * .018f), (int)(screenWidth * .012f));
        panel.AddView(form, new FrameLayout.LayoutParams(-1, -1));
        var title = new PixelTextView(this, "Налаштування SMB", Android.Graphics.Color.Rgb(255, 250, 235), (int)(screenWidth * .041f));
        form.AddView(title, new LinearLayout.LayoutParams(-1, (int)(screenWidth * .05f)));

        host = AddField(form, "IP сервера", prefs.GetString("host", DefaultHost)!, InputTypes.ClassText);
        share = AddField(form, "SMB-ресурс", prefs.GetString("share", DefaultShare)!, InputTypes.ClassText);
        username = AddField(form, "Користувач", prefs.GetString("username", DefaultUsername)!, InputTypes.ClassText);
        password = AddField(form, "Пароль", prefs.GetString("password", DefaultPassword)!, InputTypes.ClassText | InputTypes.TextVariationPassword);
        remotePath = AddField(form, "Файл конфіга", prefs.GetString("path", "Configs/RetroArch-master.cfg")!, InputTypes.ClassText);
        Place(root, panel, .09f, .17f, .82f, .56f);

        AddSettingsAction(root, blur, "Назад", .09f, .035f, .20f, .10f,
            () => { SaveSettings(false); BuildHome(); }, backArrow: true);
        testButton = AddSettingsAction(root, blur, "Перевірити з’єднання", .30f, .75f, .40f, .10f,
            () => _ = TestConnection());
        status = CreateSmbStatusView();
        if (message != null) status.Text = message;
        Place(root, status, .09f, .87f, .82f, .075f);
        testButton.Enabled = checkingConnection == null;

        preferredFocus = host;
        ShowLayeredScreen(root);
        _ = CheckSmbAccess();
    }

    TextView CreateSmbStatusView()
    {
        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var view = new PixelTextView(this, smbStatusText, StatusColor(), (int)(screenWidth * .026f))
        { Gravity = GravityFlags.Center, Background = PixelPanel(Android.Graphics.Color.Rgb(13, 25, 48), Android.Graphics.Color.Rgb(99, 147, 185)) };
        return view;
    }

    Android.Graphics.Color StatusColor() => smbStatusAvailable switch
    {
        true => Android.Graphics.Color.Rgb(135, 244, 189),
        false => Android.Graphics.Color.Rgb(255, 205, 145),
        _ => Android.Graphics.Color.Rgb(197, 232, 250)
    };

    void SetSmbStatus(string text, bool? available)
    {
        smbStatusText = text;
        smbStatusAvailable = available;
        foreach (var view in new[] { homeStatus, status })
        {
            if (view == null) continue;
            view.Text = text;
            view.SetTextColor(StatusColor());
        }
    }

    FrameLayout AddSettingsAction(FrameLayout root, Android.Graphics.Bitmap? blur, string description,
        float x, float y, float width, float height, Action action, bool backArrow = false)
    {
        var layer = new FrameLayout(this) { Focusable = true, FocusableInTouchMode = true, Clickable = true, ContentDescription = description };
        layer.Id = View.GenerateViewId();
        var surface = new PixelMenuButton.ButtonSurface(this, blur, x, y, width, height);
        layer.AddView(surface, new FrameLayout.LayoutParams(-1, -1));
        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var text = new PixelTextView(this, description, Android.Graphics.Color.Rgb(255, 250, 235), (int)(screenWidth * .032f))
        { Gravity = GravityFlags.Center };
        var textLayout = new FrameLayout.LayoutParams(-1, -1);
        if (backArrow)
        {
            var arrowSize = (int)(screenWidth * .026f);
            var arrowLayout = new FrameLayout.LayoutParams(arrowSize, arrowSize, GravityFlags.Left | GravityFlags.CenterVertical);
            arrowLayout.LeftMargin = (int)(screenWidth * .018f);
            layer.AddView(new PixelBackArrow(this), arrowLayout);
            textLayout.LeftMargin = (int)(screenWidth * .045f);
        }
        layer.AddView(text, textLayout);
        layer.FocusChange += (_, e) => surface.SetFocused(e.HasFocus);
        layer.FocusChange += (_, e) => { if (e.HasFocus) PlayTone(Android.Media.Tone.PropBeep, 45); };
        layer.Click += (_, _) => { PlayTone(Android.Media.Tone.PropBeep2, 65); action(); };
        Place(root, layer, x, y, width, height);
        return layer;
    }

    void SelectMainControl(int index, bool playSound)
    {
        if (mainControls.Count != 5) return;
        if (index == activeControl && mainControls[index].HasFocus) return;
        mainControls[index].RequestFocus();
    }

    TextView AddField(LinearLayout parent, string label, string value, InputTypes inputType)
    {
        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var name = new PixelTextView(this, label, Android.Graphics.Color.Rgb(197, 232, 250), (int)(screenWidth * .027f));
        row.AddView(name, new LinearLayout.LayoutParams((int)(screenWidth * .20f), -1));
        var edit = new TextView(this) { Text = value, Focusable = true, Clickable = true, Gravity = GravityFlags.CenterVertical, ContentDescription = label };
        edit.SetSingleLine(true);
        edit.SetTextColor(Android.Graphics.Color.White);
        edit.SetTextSize(Android.Util.ComplexUnitType.Px, Math.Max(8, (int)(screenWidth * .027f) / 8 * 8));
        edit.SetTypeface(PixelTextView.GetMenuTypeface(this), Android.Graphics.TypefaceStyle.Normal);
        edit.Paint!.AntiAlias = false;
        edit.Background = PixelPanel(Android.Graphics.Color.Rgb(22, 38, 66), Android.Graphics.Color.Rgb(108, 146, 180));
        edit.SetPadding(Dp(10), 0, Dp(10), 0);
        if ((inputType & InputTypes.TextVariationPassword) == InputTypes.TextVariationPassword)
            edit.TransformationMethod = Android.Text.Method.PasswordTransformationMethod.Instance;
        edit.FocusChange += (_, e) =>
        {
            edit.Background = PixelPanel(Android.Graphics.Color.Rgb(22, 38, 66), e.HasFocus ? Cyan : Android.Graphics.Color.Rgb(108, 146, 180));
            edit.SetPadding(Dp(10), 0, Dp(10), 0);
            if (e.HasFocus) PlayTone(Android.Media.Tone.PropBeep, 45);
        };
        edit.Click += (_, _) => OpenFieldEditor(edit, label, inputType);
        var editLayout = new LinearLayout.LayoutParams(0, -1, 1);
        editLayout.TopMargin = Dp(3); editLayout.BottomMargin = Dp(3);
        row.AddView(edit, editLayout);
        parent.AddView(row, new LinearLayout.LayoutParams(-1, 0, 1));
        return edit;
    }

    void OpenFieldEditor(TextView source, string label, InputTypes inputType)
    {
        if (settingsRoot == null || editingOverlay != null) return;
        editingSource = source;
        var overlay = new FrameLayout(this) { Background = new Android.Graphics.Drawables.ColorDrawable(Android.Graphics.Color.Rgb(13, 23, 43)) };
        editingOverlay = overlay;
        for (var i = 0; i < settingsRoot.ChildCount; i++)
            settingsRoot.GetChildAt(i)!.Visibility = ViewStates.Invisible;
        settingsRoot.AddView(overlay, new FrameLayout.LayoutParams(-1, -1));
        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var title = new PixelTextView(this, label, Android.Graphics.Color.Rgb(255, 250, 235), (int)(screenWidth * .042f));
        Place(overlay, title, .09f, .035f, .82f, .10f);
        var editor = new FieldEditText(this, () => CloseFieldEditor()) { Text = source.Text, InputType = inputType, ImeOptions = ImeAction.Done };
        fieldEditor = editor;
        editor.SetSingleLine(true);
        editor.SetTextColor(Android.Graphics.Color.White);
        editor.SetTextSize(Android.Util.ComplexUnitType.Px, Math.Max(8, (int)(screenWidth * .032f) / 8 * 8));
        editor.SetTypeface(PixelTextView.GetMenuTypeface(this), Android.Graphics.TypefaceStyle.Normal);
        editor.Paint!.AntiAlias = false;
        editor.Background = PixelPanel(Android.Graphics.Color.Rgb(22, 38, 66), Cyan);
        editor.SetPadding(Dp(12), 0, Dp(12), 0);
        if ((inputType & InputTypes.TextVariationPassword) == InputTypes.TextVariationPassword)
            editor.TransformationMethod = Android.Text.Method.PasswordTransformationMethod.Instance;
        Place(overlay, editor, .09f, .15f, .82f, .12f);
        editor.TextChanged += (_, _) =>
        {
            source.Text = editor.Text ?? "";
            SaveSettings(false);
        };
        editor.EditorAction += (_, e) =>
        {
            if (e.ActionId != ImeAction.Done) return;
            e.Handled = true;
            CloseFieldEditor();
        };
        preferredFocus = editor;
        editor.PostDelayed(() =>
        {
            if (fieldEditor != editor) return;
            editor.RequestFocus();
            editor.SetSelection(editor.Text?.Length ?? 0);
            (GetSystemService(InputMethodService) as InputMethodManager)?.ShowSoftInput(editor, ShowFlags.Implicit);
        }, 150);
    }

    sealed class FieldEditText : EditText
    {
        readonly Action close;
        public FieldEditText(Context context, Action close) : base(context) => this.close = close;

        public override bool OnKeyPreIme(Keycode keyCode, KeyEvent? e)
        {
            if (keyCode != Keycode.Back) return base.OnKeyPreIme(keyCode, e);
            if (e?.Action == KeyEventActions.Up) close();
            return true;
        }
    }

    void CloseFieldEditor()
    {
        if (settingsRoot == null || editingOverlay == null || fieldEditor == null || editingSource == null) return;
        editingSource.Text = fieldEditor.Text ?? "";
        SaveSettings(false);
        (GetSystemService(InputMethodService) as InputMethodManager)?.HideSoftInputFromWindow(fieldEditor.WindowToken, HideSoftInputFlags.None);
        var source = editingSource;
        settingsRoot.RemoveView(editingOverlay);
        for (var i = 0; i < settingsRoot.ChildCount; i++)
            settingsRoot.GetChildAt(i)!.Visibility = ViewStates.Visible;
        editingOverlay = null; fieldEditor = null; editingSource = null;
        preferredFocus = source;
        source.Post(() => source.RequestFocus());
    }

    GradientDrawable PixelPanel(Android.Graphics.Color fill, Android.Graphics.Color stroke)
    {
        var shape = new GradientDrawable();
        shape.SetColor(fill);
        shape.SetCornerRadius(0);
        shape.SetStroke(Dp(2), stroke);
        return shape;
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
        var previous = ReadSmbConnection();
        GetSharedPreferences("settings", FileCreationMode.Private)!.Edit()!
            .PutString("host", host.Text?.Trim() ?? "")
            .PutString("share", share.Text?.Trim() ?? "")
            .PutString("username", username.Text?.Trim() ?? "")
            .PutString("password", password.Text ?? "")
            .PutString("path", remotePath.Text?.Trim().Replace('\\', '/').TrimStart('/') ?? "")
            .PutInt("backgroundIndex", backgroundIndex)
            .Apply();
        if (previous != ReadSmbConnection())
        {
            smbCheckVersion++;
            checkingConnection = null;
            if (testButton != null) testButton.Enabled = true;
            SetSmbStatus("Параметри змінено. Перевір з’єднання.", null);
        }
        if (showStatus) SetSmbStatus("Параметри збережено.", null);
    }

    SmbConnection ReadSmbConnection()
    {
        var prefs = GetSharedPreferences("settings", FileCreationMode.Private)!;
        return new SmbConnection(prefs.GetString("host", DefaultHost)?.Trim() ?? "",
            prefs.GetString("share", DefaultShare)?.Trim() ?? "", prefs.GetString("username", DefaultUsername)?.Trim() ?? "",
            prefs.GetString("password", DefaultPassword) ?? "", prefs.GetString("path", "Configs/RetroArch-master.cfg")?.Trim() ?? "");
    }

    async Task TestConnection()
    {
        SaveSettings(false);
        await CheckSmbAccess(playSound: true);
    }

    async Task CheckSmbAccess(bool playSound = false)
    {
        var connection = ReadSmbConnection();
        if (!connection.Complete)
        {
            SetSmbStatus("Заповни всі поля SMB для перевірки доступу.", null);
            return;
        }
        if (!IPAddress.TryParse(connection.Host, out _))
        {
            SetSmbStatus("Вкажи коректну IP-адресу сервера.", false);
            return;
        }
        if (checkingConnection == connection) return;
        var version = ++smbCheckVersion;
        checkingConnection = connection;
        if (testButton != null) testButton.Enabled = false;
        SetSmbStatus("Перевіряю з’єднання…", null);
        try
        {
            await Task.Run(() => ProbeSmb(connection.Host, connection.Share, connection.Username, connection.Password));
            if (version != smbCheckVersion) return;
            SetSmbStatus("З’єднання встановлено. Ресурс доступний.", true);
            if (playSound) PlayTone(Android.Media.Tone.PropAck, 100);
        }
        catch (SmbUserException ex)
        {
            Android.Util.Log.Warn("RetroArchSync", ex.Diagnostic);
            if (version != smbCheckVersion) return;
            SetSmbStatus(ex.Message, false);
            if (playSound) PlayTone(Android.Media.Tone.PropNack, 100);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "SMB check: " + ex.GetType().Name);
            if (version != smbCheckVersion) return;
            SetSmbStatus("Не вдалося перевірити з’єднання. Перевір мережу й адресу сервера.", false);
            if (playSound) PlayTone(Android.Media.Tone.PropNack, 100);
        }
        finally
        {
            if (version == smbCheckVersion)
            {
                checkingConnection = null;
                if (testButton != null) testButton.Enabled = true;
            }
        }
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
        catch (SmbUserException ex)
        {
            Android.Util.Log.Warn("RetroArchSync", ex.Diagnostic);
            Toast.MakeText(this, ex.Message, ToastLength.Long)?.Show();
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Sync: " + ex.GetType().Name);
            Toast.MakeText(this, "Не вдалося синхронізувати конфіг. Перевір налаштування й доступ до папки.", ToastLength.Long)?.Show();
        }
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

    sealed class SmbUserException : Exception
    {
        public string Diagnostic { get; }
        public SmbUserException(string message, string diagnostic) : base(message) => Diagnostic = diagnostic;
    }

    static SmbUserException SmbFailure(string stage, NTStatus code)
    {
        var message = (stage, code.ToString()) switch
        {
            ("login", _) => "Сервер не прийняв вхід. Перевір користувача й пароль.",
            ("share", "STATUS_ACCESS_DENIED") => "Немає доступу до ресурсу. Перевір права користувача.",
            ("share", "STATUS_BAD_NETWORK_NAME") => "Ресурс не знайдено. Перевір його назву.",
            ("share", _) => "Не вдалося відкрити ресурс. Перевір назву й права доступу.",
            ("file", "STATUS_ACCESS_DENIED") => "Немає доступу до файлу. Перевір права читання.",
            ("file", _) => "Файл конфіга недоступний. Перевір його шлях.",
            _ => "Не вдалося прочитати конфіг. Перевір доступ до файлу."
        };
        return new SmbUserException(message, $"SMB {stage}: {code}");
    }

    static void ProbeSmb(string host, string shareName, string username, string password)
    {
        var client = new SMB2Client();
        if (!client.Connect(IPAddress.Parse(host), SMBTransportType.DirectTCPTransport))
            throw new SmbUserException("Сервер не відповідає. Перевір адресу й мережу.", "SMB connect failed");
        try
        {
            var login = client.Login("", username, password);
            if (login != NTStatus.STATUS_SUCCESS) throw SmbFailure("login", login);
            var store = client.TreeConnect(shareName, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS) throw SmbFailure("share", treeStatus);
            store.Disconnect();
        }
        finally { client.Logoff(); client.Disconnect(); }
    }

    static byte[] DownloadSmb(string host, string share, string path, string username, string password)
    {
        var client = new SMB2Client();
        if (!client.Connect(IPAddress.Parse(host), SMBTransportType.DirectTCPTransport))
            throw new SmbUserException("Сервер не відповідає. Перевір адресу й мережу.", "SMB connect failed");
        try
        {
            var login = client.Login("", username, password);
            if (login != NTStatus.STATUS_SUCCESS) throw SmbFailure("login", login);
            var store = client.TreeConnect(share, out var treeStatus);
            if (treeStatus != NTStatus.STATUS_SUCCESS) throw SmbFailure("share", treeStatus);
            try
            {
                var normalizedPath = path.Replace('/', '\\');
                var open = store.CreateFile(out var handle, out _, normalizedPath, AccessMask.GENERIC_READ | AccessMask.SYNCHRONIZE,
                    SMBLibrary.FileAttributes.Normal, ShareAccess.Read, CreateDisposition.FILE_OPEN,
                    CreateOptions.FILE_NON_DIRECTORY_FILE | CreateOptions.FILE_SYNCHRONOUS_IO_ALERT, null);
                if (open != NTStatus.STATUS_SUCCESS) throw SmbFailure("file", open);
                try
                {
                    using var output = new MemoryStream(); long offset = 0;
                    while (true)
                    {
                        var read = store.ReadFile(out var chunk, handle, offset, (int)client.MaxReadSize);
                        if (read == NTStatus.STATUS_END_OF_FILE) break;
                        if (read != NTStatus.STATUS_SUCCESS) throw SmbFailure("read", read);
                        if (chunk.Length == 0) break;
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
        if (editingOverlay != null) CloseFieldEditor();
        else if (settingsVisible) { SaveSettings(false); BuildHome(); }
        else base.OnBackPressed();
    }
}
