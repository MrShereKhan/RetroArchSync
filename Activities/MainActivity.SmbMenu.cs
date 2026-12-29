using Android.App;
using Android.Content;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Android.Graphics.Drawables;
using Path = System.IO.Path;

namespace RetroArchSync;

public partial class MainActivity
{
    TextView host = null!, share = null!, username = null!, password = null!, remotePath = null!;
    TextView configFile = null!;
    readonly Dictionary<string, View> settingsFocusViews = new();
    FrameLayout? settingsRoot, editingOverlay;
    EditText? fieldEditor;
    TextView? editingSource;
    FrameLayout testButton = null!;
    bool openBrowserAfterPermission;

    void BuildSmbSettings()
    {
        settingsVisible = true;
        settingsFocusViews.Clear();
        homeStatus = null;
        var connection = preferences.LoadSmb();
        var destination = preferences.LoadDestination();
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

        host = AddField(form, "IP сервера", connection.Host, InputTypes.ClassText);
        share = AddField(form, "SMB-ресурс", connection.Share, InputTypes.ClassText);
        username = AddField(form, "Користувач", connection.Username, InputTypes.ClassText);
        password = AddField(form, "Пароль", connection.Password, InputTypes.ClassText | InputTypes.TextVariationPassword);
        remotePath = AddField(form, "Папка конфігів", connection.ConfigFolder.Length == 0 ? "/" : connection.ConfigFolder, InputTypes.ClassText, ChooseSmbFolder);
        configFile = AddField(form, "Папка RetroArch", Path.GetDirectoryName(destination.NormalizedDirectory) ?? "", InputTypes.ClassText, ChooseConfigDirectory);
        Place(root, panel, .09f, .17f, .82f, .56f);

        AddSettingsAction(root, blur, "Назад", .09f, .035f, .20f, .10f,
            () => { SaveSettings(false); BuildHome(); }, backArrow: true);
        testButton = AddSettingsAction(root, blur, "Перевірити SMB", .30f, .75f, .40f, .10f,
            () => _ = TestConnection());
        status = CreateSmbStatusView();
        Place(root, status, .09f, .87f, .82f, .075f);
        testButton.Enabled = checkingConnection == null;

        var lastFocus = preferences.GetFocus("settings");
        preferredFocus = lastFocus != null && settingsFocusViews.TryGetValue(lastFocus, out var last) ? last : host;
        ShowLayeredScreen(root);
        preferredFocus.Post(() => preferredFocus?.RequestFocus());
        _ = CheckSmbAccess();
    }

    void ChooseSmbFolder()
    {
        SaveSettings(false);
        browserRemote = true;
        _ = BrowseSmb(preferences.LoadSmb().ConfigFolder);
    }

    void ChooseConfigDirectory()
    {
        browserRemote = false;
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && Android.OS.Environment.IsExternalStorageManager)
        {
            BrowseConfigDirectory();
            return;
        }
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            Toast.MakeText(this, "Для провідника потрібен доступ до файлів.", ToastLength.Long)?.Show();
            return;
        }
        try
        {
            var access = new Intent("android.settings.MANAGE_APP_ALL_FILES_ACCESS_PERMISSION",
                Android.Net.Uri.Parse("package:" + PackageName));
            openBrowserAfterPermission = true;
            StartActivity(access);
            Toast.MakeText(this, "Дозволь доступ до файлів для вибору папки.", ToastLength.Long)?.Show();
        }
        catch (ActivityNotFoundException)
        {
            openBrowserAfterPermission = false;
            Toast.MakeText(this, "ТВ не підтримує надання доступу до файлів.", ToastLength.Long)?.Show();
        }
    }

    void SelectConfigDirectory(string directory)
    {
        if (romDirectoryBrowsing)
        {
            preferences.RomDirectory = directory;
            romDirectoryChosen = true;
            romDestinationConfirmed = true;
            return;
        }
        if (browserRemote)
        {
            preferences.SaveSmb(preferences.LoadSmb() with { ConfigFolder = directory });
            Toast.MakeText(this, "Папку конфігів збережено.", ToastLength.Short)?.Show();
            return;
        }
        // The user picks the RetroArch folder. Configs are kept in its config folder.
        preferences.SaveDestinationDirectory(Path.GetFileName(directory) == "config" ? directory : Path.Combine(directory, "config"));
        EnsureDirectConfigDirectory();
        RefreshConfigAvailability();
        Toast.MakeText(this, "Папку RetroArch збережено.", ToastLength.Short)?.Show();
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
        TrackSettingsFocus(layer, description);
        layer.FocusChange += (_, e) => { if (e.HasFocus) PlayTone(Android.Media.Tone.PropBeep, 45); };
        layer.Click += (_, _) => { PlayTone(Android.Media.Tone.PropBeep2, 65); action(); };
        Place(root, layer, x, y, width, height);
        return layer;
    }

    TextView AddField(LinearLayout parent, string label, string value, InputTypes inputType, Action? choose = null)
    {
        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var name = new PixelTextView(this, label, Android.Graphics.Color.Rgb(197, 232, 250), (int)(screenWidth * .027f));
        row.AddView(name, new LinearLayout.LayoutParams((int)(screenWidth * .20f), -1));
        var edit = new TextView(this) { Text = value, Focusable = true, Clickable = true, Gravity = GravityFlags.CenterVertical, ContentDescription = label };
        TrackSettingsFocus(edit, label);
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
        edit.Click += (_, _) =>
        {
            if (choose != null) choose();
            else OpenFieldEditor(edit, label, inputType);
        };
        var editLayout = new LinearLayout.LayoutParams(0, -1, 1);
        editLayout.TopMargin = Dp(3); editLayout.BottomMargin = Dp(3);
        row.AddView(edit, editLayout);
        parent.AddView(row, new LinearLayout.LayoutParams(-1, 0, 1));
        return edit;
    }

    void TrackSettingsFocus(View view, string key)
    {
        settingsFocusViews[key] = view;
        view.FocusChange += (_, e) =>
        {
            if (!e.HasFocus) return;
            preferredFocus = view;
            preferences.SaveFocus("settings", key);
        };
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

}
