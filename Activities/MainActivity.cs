using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace RetroArchSync;

[Activity(Label = "RetroArch Sync", MainLauncher = true, Exported = true)]
[IntentFilter(new[] { Intent.ActionMain }, Categories = new[] { "android.intent.category.LEANBACK_LAUNCHER" })]
public partial class MainActivity : Activity
{
    static readonly string BuildNumber = typeof(MainActivity).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .Cast<System.Reflection.AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "RetroBuildNumber")?.Value ?? "unknown";
    // The SDK appends the commit to the informational version, for example "1.1+3f2a49f8...".
    static readonly string BuildCommit = typeof(MainActivity).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .Cast<System.Reflection.AssemblyInformationalVersionAttribute>()
        .FirstOrDefault()?.InformationalVersion.Split('+') is [_, { Length: >= 7 } commit] ? " · " + commit[..7] : "";
    AppSettings preferences = null!;
    const int ConfigFolderRequest = 43;
    TextView status = null!;
    TextView? homeStatus;
    string smbStatusText = "Заповни налаштування SMB для перевірки доступу.";
    bool? smbStatusAvailable;
    bool configFileReady;
    bool configFolderReady;
    int smbCheckVersion;
    SmbConnection? checkingConnection;
    View? preferredFocus;
    readonly List<PixelMenuButton> mainControls = new();
    const int HomeControls = 6, RetroArchControl = 4;
    static readonly string[] HomeTitles = { "Ігри", "Оновити конфіг", "Синхронізувати ігри", "Ресурси RetroArch", "Меню RetroArch", "Налаштування SMB" };
    static readonly string[] HomeSubtitles = { "Вибрати й грати", "З SMB та запуск", "Ігри й обкладинки", "Фони та GitHub" };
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
    int? pendingHomeFocus;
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
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            backCallback = new BackCallback(this);
            OnBackInvokedDispatcher?.RegisterOnBackInvokedCallback(
                Android.Window.IOnBackInvokedDispatcher.PriorityDefault, backCallback);
        }
        ActionBar?.Hide();
        Window?.SetFlags(WindowManagerFlags.KeepScreenOn, WindowManagerFlags.KeepScreenOn);
        preferences = new AppSettings(this);
        if (int.TryParse(preferences.GetFocus("home"), out var savedFocus))
            activeControl = Math.Clamp(savedFocus, 0, HomeControls - 1);
        backgroundIndex = Math.Clamp(preferences.BackgroundIndex, 0, homeBackgrounds.Length - 1);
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
            var folderId = Android.Provider.DocumentsContract.GetTreeDocumentId(data.Data);
            var parts = folderId?.Split(':', 2);
            if (parts == null || parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]))
            {
                Toast.MakeText(this, "Цю папку неможливо використати для запуску RetroArch.", ToastLength.Long)?.Show();
                return;
            }
            var flags = data.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
            ContentResolver!.TakePersistableUriPermission(data.Data, flags);
            preferences.ConfigFolderUri = data.Data.ToString();
            var root = parts[0] == "primary" ? "/storage/emulated/0" : "/storage/" + parts[0];
            SelectConfigDirectory(root + "/" + parts[1]);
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
        if (romPermissionPending)
        {
            romPermissionPending = false;
            if (OperatingSystem.IsAndroidVersionAtLeast(30) && Android.OS.Environment.IsExternalStorageManager)
                OpenRomDirectoryPicker(romPickerFromPlatforms);
            else if (romPickerFromPlatforms) _ = ShowRomPlatforms();
            else BuildHome();
        }
        EnsureDirectConfigDirectory();
        if (preferences != null) RefreshConfigAvailability();
        if (openBrowserAfterPermission)
        {
            openBrowserAfterPermission = false;
            if (OperatingSystem.IsAndroidVersionAtLeast(30) && Android.OS.Environment.IsExternalStorageManager)
                BrowseConfigDirectory();
            else Toast.MakeText(this, "Доступ до файлів не надано.", ToastLength.Long)?.Show();
        }
        preferredFocus?.PostDelayed(() => preferredFocus?.RequestFocus(), 500);
        if (preferences != null) _ = CheckSmbAccess();
        ContinueRestart();
        ContinueGame();
        StartIdleWatch();
    }

    protected override void OnPause()
    {
        StopIdleWatch();
        base.OnPause();
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (HandleScreensaverKey(e)) return true;
        // While a field is edited, the buttons belong to the on-screen keyboard.
        if (e == null || editingOverlay != null) return base.DispatchKeyEvent(e);
        var mapped = Gamepad.Map(e);
        if (mapped == Keycode.Unknown) return true;
        if (mapped == Keycode.Back)
        {
            // On the home screen B does nothing, so it cannot close the app by accident.
            if (e.Action == KeyEventActions.Up && !e.IsCanceled) HandleBack();
            return true;
        }
        var key = mapped is { } code ? Gamepad.WithKey(e, code) : e;
        if (Gamepad.IsHeldConfirm(key)) return true;
        return HandleMenuKey(key) || mapped != null;
    }

    // The home buttons form three rows of two. Buttons that are not available are skipped.
    int HomeNeighbor(Keycode key)
    {
        int row = activeControl / 2, column = activeControl % 2;
        if (key is Keycode.DpadLeft or Keycode.DpadRight)
        {
            var side = row * 2 + (key == Keycode.DpadLeft ? 0 : 1);
            return mainControls[side].Enabled ? side : activeControl;
        }
        var step = key == Keycode.DpadUp ? -1 : 1;
        for (row += step; row >= 0 && row < HomeControls / 2; row += step)
            foreach (var index in new[] { row * 2 + column, row * 2 + 1 - column })
                if (mainControls[index].Enabled) return index;
        return activeControl;
    }

    bool HandleMenuKey(KeyEvent e)
    {
        if (gameView != null) return HandleGamesKey(e);
        // The remote changes the background when Up or Down is held, so it moves on release. A gamepad has L and R for that.
        var remote = !Gamepad.IsSource(e);
        if (!settingsVisible && e.Action == KeyEventActions.Down &&
            e.KeyCode is Keycode.DpadUp or Keycode.DpadDown or Keycode.DpadLeft or Keycode.DpadRight)
            pendingHomeFocus = null;
        if (settingsVisible && editingOverlay == null && e.KeyCode is Keycode.DpadCenter or Keycode.Enter or Keycode.NumpadEnter
            && CurrentFocus is TextView focused && (focused == host || focused == share || focused == username || focused == password
                || focused == remotePath || focused == configFile))
        {
            if (e.Action == KeyEventActions.Down && e.RepeatCount == 0) focused.PerformClick();
            return true;
        }

        if (!settingsVisible && mainControls.Count == HomeControls && remote && e.KeyCode == Keycode.DpadUp)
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
                    SelectMainControl(HomeNeighbor(Keycode.DpadUp), true);
                return true;
            }
        }

        if (!settingsVisible && mainControls.Count == HomeControls && remote && e.KeyCode == Keycode.DpadDown)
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
                    SelectMainControl(HomeNeighbor(Keycode.DpadDown), true);
                return true;
            }
        }

        if (!settingsVisible && !romScreenVisible && !browserVisible && e.Action == KeyEventActions.Down)
        {
            if (e.KeyCode == Keycode.PageUp)
            {
                if (e.RepeatCount == 0) CycleHomeBackground(-1);
                return true;
            }
            if (e.KeyCode == Keycode.PageDown)
            {
                if (e.RepeatCount == 0) CycleHomeBackground(1);
                return true;
            }
        }

        if (!settingsVisible && mainControls.Count == HomeControls && e.Action == KeyEventActions.Down)
        {
            int next = activeControl;
            switch (e.KeyCode)
            {
                case Keycode.DpadLeft: next = HomeNeighbor(Keycode.DpadLeft); break;
                case Keycode.DpadRight: next = HomeNeighbor(Keycode.DpadRight); break;
                case Keycode.DpadUp: next = HomeNeighbor(Keycode.DpadUp); break;
                case Keycode.DpadDown: next = HomeNeighbor(Keycode.DpadDown); break;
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
        resourceCancellation?.Cancel();
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && backCallback != null)
            OnBackInvokedDispatcher?.UnregisterOnBackInvokedCallback(backCallback);
        backCallback?.Dispose();
        backCallback = null;
        currentBackgroundBitmap?.Recycle();
        currentBackgroundBitmap = null;
        tone?.Release();
        tone?.Dispose();
        tone = null;
        base.OnDestroy();
    }

    void BuildHome()
    {
        romScreenVisible = false;
        EnsureDirectConfigDirectory();
        pendingHomeFocus = int.TryParse(preferences.GetFocus("home"), out var saved) && saved is >= 0 and < HomeControls
            ? saved : Math.Clamp(activeControl, 0, HomeControls - 1);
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
        AddMenuButton(root, HomeTitles[0], Resource.Drawable.ic_menu_launch, .055f, .225f, .435f, .225f, () => _ = OpenGames(), subtitle: HomeSubtitles[0]);
        AddMenuButton(root, HomeTitles[1], Resource.Drawable.ic_menu_config, .51f, .225f, .435f, .225f, () => _ = UpdateConfigAndLaunch(), subtitle: HomeSubtitles[1]);
        AddMenuButton(root, HomeTitles[2], Resource.Drawable.ic_menu_roms, .055f, .47f, .435f, .225f, BeginRomSetup, subtitle: HomeSubtitles[2]);
        AddMenuButton(root, HomeTitles[3], Resource.Drawable.ic_menu_resources, .51f, .47f, .435f, .225f, () => _ = CopyResources(), subtitle: HomeSubtitles[3]);
        AddMenuButton(root, HomeTitles[4], Resource.Drawable.ic_menu_launch, .055f, .72f, .435f, .105f, LaunchWithLocalConfig, compact: true);
        AddMenuButton(root, HomeTitles[5], Resource.Drawable.ic_menu_smb, .51f, .72f, .435f, .105f, () => BuildSmbSettings(), compact: true);
        homeStatus = CreateSmbStatusView();
        Place(root, homeStatus, .09f, .87f, .82f, .075f);
        preferredFocus = mainControls[0];
        ShowLayeredScreen(root);
        RefreshConfigAvailability();
        RestoreHomeFocus();
        _ = CheckSmbAccess();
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
            preferredFocus = button;
            if (pendingHomeFocus == null || pendingHomeFocus == index)
            {
                pendingHomeFocus = null;
                preferences.SaveFocus("home", index.ToString());
            }
            PlayTone(Android.Media.Tone.PropBeep, 45);
        };
        button.Click += (_, _) => { PlayTone(Android.Media.Tone.PropBeep2, 65); action(); };
        Place(root, button, x, y, width, height);
    }

    void RefreshConfigAvailability()
    {
        configFolderReady = HasConfigFolderAccess();
        if (mainControls.Count != HomeControls || settingsVisible) return;
        SetMenuAvailable(0, HasDirectConfigAccess());
        SetMenuAvailable(1, smbStatusAvailable == true && configFileReady && configFolderReady);
        SetMenuAvailable(2, smbStatusAvailable == true);
        SetMenuAvailable(3, HasDirectConfigAccess());
        RestoreHomeFocus();
        if (smbStatusAvailable == true)
        {
            if (homeStatus != null) homeStatus.Text = !configFileReady ? "Файл конфіга SMB недоступний."
                : !configFolderReady ? "Перевір локальну папку й доступ у налаштуваннях SMB."
                : "SMB і конфіг готові до запуску.";
        }
    }

    void RestoreHomeFocus()
    {
        if (settingsVisible || mainControls.Count != HomeControls || pendingHomeFocus is not int index) return;
        var target = mainControls[index].Enabled ? mainControls[index] : mainControls[RetroArchControl];
        preferredFocus = target;
        target.Post(() =>
        {
            if (!settingsVisible && pendingHomeFocus != null) target.RequestFocus();
        });
    }

    void SetMenuAvailable(int index, bool available)
    {
        var button = mainControls[index];
        button.Enabled = available;
        button.Focusable = available;
        button.Clickable = available;
        button.Alpha = available ? 1f : .45f;
        if (!available && activeControl == index)
        {
            activeControl = RetroArchControl;
            preferredFocus = mainControls[RetroArchControl];
            preferredFocus.RequestFocus();
        }
    }

    bool HasConfigFolderAccess()
    {
        var destination = preferences.LoadDestination();
        if (!destination.Valid) return false;
        if (HasDirectConfigAccess()) return true;
        var saved = preferences.ConfigFolderUri;
        if (string.IsNullOrWhiteSpace(saved)) return false;
        try
        {
            var uri = Android.Net.Uri.Parse(saved);
            if (uri == null || !string.Equals(Android.Provider.DocumentsContract.GetTreeDocumentId(uri),
                    destination.DocumentId, StringComparison.OrdinalIgnoreCase)) return false;
            if (!ContentResolver!.PersistedUriPermissions.Any(p => p.Uri?.ToString() == saved && p.IsWritePermission && p.IsReadPermission))
                return false;
            var document = Android.Provider.DocumentsContract.BuildDocumentUriUsingTree(uri,
                Android.Provider.DocumentsContract.GetTreeDocumentId(uri));
            if (document == null) return false;
            using var cursor = ContentResolver.Query(document, new[] { "mime_type", "flags" }, null, null, null);
            return cursor != null && cursor.MoveToFirst()
                && cursor.GetString(0) == "vnd.android.document/directory"
                && (cursor.GetInt(1) & 8) != 0;
        }
        catch { return false; }
    }

    bool HasDirectConfigAccess()
    {
        var destination = preferences.LoadDestination();
        return destination.Valid && OperatingSystem.IsAndroidVersionAtLeast(30)
            && Android.OS.Environment.IsExternalStorageManager
            && Directory.Exists(destination.NormalizedDirectory) && CanWriteConfigDirectory();
    }

    bool CanWriteConfigDirectory()
    {
        using var directory = new Java.IO.File(preferences.LoadDestination().NormalizedDirectory);
        return directory.CanWrite();
    }

    bool EnsureDirectConfigDirectory()
    {
        var destination = preferences.LoadDestination();
        if (!destination.Valid || !OperatingSystem.IsAndroidVersionAtLeast(30) || !Android.OS.Environment.IsExternalStorageManager)
            return false;
        try
        {
            Directory.CreateDirectory(destination.NormalizedDirectory);
            return CanWriteConfigDirectory();
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Config directory: " + ex.GetType().Name);
            return false;
        }
    }

    void CycleHomeBackground(int direction)
    {
        backgroundIndex = (backgroundIndex + direction + homeBackgrounds.Length) % homeBackgrounds.Length;
        preferences.BackgroundIndex = backgroundIndex;
        if (mainControls.Count == HomeControls) BuildHome();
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
        var screenWidth = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var build = new PixelTextView(this, "#" + BuildNumber + BuildCommit, Android.Graphics.Color.White, Math.Max(24, (int)(screenWidth * .022f)))
        {
            Gravity = GravityFlags.Right | GravityFlags.CenterVertical
        };
        Place(root, build, .64f, .94f, .34f, .055f);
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

    void SelectMainControl(int index, bool playSound)
    {
        if (mainControls.Count != HomeControls) return;
        if (!mainControls[index].Enabled) return;
        if (index == activeControl && mainControls[index].HasFocus) return;
        mainControls[index].RequestFocus();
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

    bool HandleBack()
    {
        if (screensaver != null) { HideScreensaver(); return true; }
        if (browserVisible) { BrowserBack(); return true; }
        if (gameView != null) { CloseGames(); return true; }
        if (romScreenVisible)
        {
            if (romCopyCancellation != null) { romCopyCancellation.Cancel(); return true; }
            romScreenVisible = false;
            BuildHome();
            return true;
        }
        if (resourceCancellation != null && !settingsVisible) { resourceCancellation.Cancel(); return true; }
        if (editingOverlay != null) { CloseFieldEditor(); return true; }
        if (settingsVisible) { SaveSettings(false); BuildHome(); return true; }
        return false;
    }

    BackCallback? backCallback;

    sealed class BackCallback : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
    {
        readonly MainActivity activity;
        public BackCallback(MainActivity activity) => this.activity = activity;
        public void OnBackInvoked()
        {
            if (!activity.HandleBack()) activity.Finish();
        }
    }

    // Android versions before 33 use the legacy back callback.
#pragma warning disable CA1422
    public override void OnBackPressed()
    {
        if (!HandleBack()) base.OnBackPressed();
    }
#pragma warning restore CA1422
}
