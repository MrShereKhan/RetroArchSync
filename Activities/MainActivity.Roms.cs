using Android.Graphics;
using Android.Views;
using Android.Widget;
using Path = System.IO.Path;

namespace RetroArchSync;

public partial class MainActivity
{
    bool romScreenVisible, romDirectoryBrowsing, romDirectoryChosen, romPickerFromPlatforms, romPermissionPending, romDestinationConfirmed;
    int romScreenVersion;
    CancellationTokenSource? romCopyCancellation;

    void BeginRomSetup()
    {
        romScreenVisible = true;
        romDestinationConfirmed = false;
        mainControls.Clear();
        // The folder is asked for once. Later it can be changed with "Папка ТВ".
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && Android.OS.Environment.IsExternalStorageManager
            && Directory.Exists(preferences.RomDirectory))
        {
            romDestinationConfirmed = true;
            _ = ShowRomPlatforms();
            return;
        }
        OpenRomDirectoryPicker(false);
    }

    void OpenRomDirectoryPicker(bool fromPlatforms)
    {
        romPickerFromPlatforms = fromPlatforms;
        romDirectoryChosen = false;
        if (!OperatingSystem.IsAndroidVersionAtLeast(30) || !Android.OS.Environment.IsExternalStorageManager)
        {
            romPermissionPending = true;
            RequestRomStorageAccess();
            if (!OperatingSystem.IsAndroidVersionAtLeast(30)) { romPermissionPending = false; BuildHome(); }
            return;
        }
        romDirectoryBrowsing = true;
        browserSelectFile = false;
        var directory = preferences.RomDirectory;
        ShowBrowser(Directory.Exists(directory) ? directory : null);
    }

    async Task ShowRomPlatforms()
    {
        romScreenVisible = true;
        settingsVisible = false;
        mainControls.Clear();
        var version = ++romScreenVersion;
        var root = NewLayeredScreen(homeBackgrounds[backgroundIndex]);
        var panel = new FrameLayout(this) { Background = PixelPanel(Color.Rgb(13, 25, 44), Color.Rgb(99, 147, 185)) };
        Place(root, panel, .04f, .035f, .92f, .93f);
        var width = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var title = new PixelTextView(this, "Синхронізація ігор", Color.Rgb(255, 250, 235), (int)(width * .039f));
        Place(root, title, .065f, .055f, .65f, .065f);
        var destination = new PixelTextView(this, preferences.RomDirectory, Color.Rgb(135, 244, 189), (int)(width * .022f));
        destination.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
        Place(root, destination, .065f, .125f, .85f, .055f);
        var status = new PixelTextView(this, "Читаю папку ROMs…", Color.Rgb(197, 232, 250), (int)(width * .021f));
        Place(root, status, .065f, .87f, .87f, .06f);
        var scroll = new ScrollView(this) { VerticalScrollBarEnabled = true };
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        scroll.AddView(list);
        Place(root, scroll, .065f, .205f, .63f, .63f);
        var selected = new HashSet<string>(preferences.LoadRomPlatforms(), StringComparer.OrdinalIgnoreCase);
        var rows = new Dictionary<string, PixelTextView>(StringComparer.OrdinalIgnoreCase);
        void UpdateCount() => status.Text = $"Вибрано платформ: {selected.Count}";
        void DrawLabel(string name)
        {
            if (rows.TryGetValue(name, out var label)) label.Text = (selected.Contains(name) ? "[x]  " : "[ ]  ") + name;
        }
        FrameLayout? copy = null;
        copy = BrowserAction(root, "Порівняти", .72f, .205f, () =>
        {
            if (selected.Count == 0) return;
            _ = SyncSelectedPlatforms(selected.ToArray(), status, copy!);
        }, false);
        void UpdateCopy()
        {
            copy.Enabled = copy.Focusable = copy.Clickable = selected.Count > 0;
            copy.Alpha = selected.Count > 0 ? 1f : .4f;
        }
        BrowserAction(root, "Папка ТВ", .72f, .335f, () =>
        {
            if (romCopyCancellation != null) return;
            OpenRomDirectoryPicker(true);
        }, true);
        var back = BrowserAction(root, "Назад", .72f, .465f, () => HandleBack(), true);
        ShowLayeredScreen(root);
        preferredFocus = back;
        try
        {
            var connection = preferences.LoadSmb();
            var entries = await Task.Run(() => SmbClientService.ListDirectory(connection, "ROMs"));
            if (!romScreenVisible || version != romScreenVersion || browserVisible) return;
            var platforms = entries.Where(e => e.Folder).Select(e => e.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            selected.IntersectWith(platforms);
            preferences.SaveRomPlatforms(selected);
            foreach (var name in platforms)
            {
                var row = new FrameLayout(this) { Focusable = true, Clickable = true, ContentDescription = name };
                void Style(bool focused) => row.Background = PixelPanel(Color.Rgb(22, 38, 61), focused ? Cyan : Color.Rgb(43, 65, 88));
                Style(false);
                var label = new PixelTextView(this, "", Color.Rgb(255, 250, 235), (int)(width * .026f));
                rows[name] = label;
                DrawLabel(name);
                var lp = new FrameLayout.LayoutParams(-1, -1);
                lp.LeftMargin = Dp(14);
                row.AddView(label, lp);
                row.FocusChange += (_, e) => { Style(e.HasFocus); if (e.HasFocus) preferredFocus = row; };
                row.Click += (_, _) =>
                {
                    if (!selected.Add(name)) selected.Remove(name);
                    preferences.SaveRomPlatforms(selected);
                    DrawLabel(name);
                    UpdateCount();
                    UpdateCopy();
                };
                var item = new LinearLayout.LayoutParams(-1, (int)((Resources?.DisplayMetrics?.HeightPixels ?? 1) * .072f));
                item.BottomMargin = Dp(4);
                list.AddView(row, item);
                if (name == platforms[0]) { preferredFocus = row; row.Post(() => row.RequestFocus()); }
            }
            UpdateCount();
            if (platforms.Length == 0) status.Text = "У папці ROMs немає платформ.";
            UpdateCopy();
        }
        catch (Exception ex)
        {
            if (romScreenVisible && version == romScreenVersion)
                status.Text = ex is SmbUserException ? ex.Message : "Не вдалося прочитати ROMs на SMB.";
        }
    }

    void RequestRomStorageAccess()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return;
        try
        {
            StartActivity(new Android.Content.Intent("android.settings.MANAGE_APP_ALL_FILES_ACCESS_PERMISSION",
                Android.Net.Uri.Parse("package:" + PackageName)));
            Toast.MakeText(this, "Надай доступ до файлів і повернись до вибору папки.", ToastLength.Long)?.Show();
        }
        catch (Android.Content.ActivityNotFoundException)
        {
            romPermissionPending = false;
            Toast.MakeText(this, "ТВ не підтримує запит доступу до файлів.", ToastLength.Long)?.Show();
            if (romPickerFromPlatforms) _ = ShowRomPlatforms();
            else BuildHome();
        }
    }

    async Task SyncSelectedPlatforms(string[] platforms, TextView status, FrameLayout button)
    {
        if (romCopyCancellation != null || !romDestinationConfirmed) return;
        if (!OperatingSystem.IsAndroidVersionAtLeast(30) || !Android.OS.Environment.IsExternalStorageManager)
        {
            RequestRomStorageAccess();
            return;
        }
        // The config folder is RetroArch/config, so its parent is the RetroArch folder.
        var config = preferences.LoadDestination();
        var root = Path.GetDirectoryName(config.NormalizedDirectory);
        if (string.IsNullOrEmpty(root))
        {
            status.Text = "Спершу вибери папку конфіга в налаштуваннях SMB.";
            return;
        }
        var cancellation = new CancellationTokenSource();
        romCopyCancellation = cancellation;
        button.Enabled = false;
        status.Text = "Порівнюю SMB і ТВ…";
        var changed = false;
        try
        {
            var connection = preferences.LoadSmb();
            var destination = preferences.RomDirectory;
            var package = FindRetroArch()?.PackageName;
            var plans = await Task.Run(() =>
            {
                using var remote = new SmbFiles(connection);
                return LibrarySync.Compare(remote, platforms, destination, root, cancellation.Token);
            });
            cancellation.Token.ThrowIfCancellationRequested();
            if (IsDestroyed) return;
            if (plans.All(p => p.Empty)) { status.Text = "Усе вже синхронізовано."; return; }

            var hasExtra = plans.Any(p => p.Extra.Count > 0);
            string[] options = hasExtra ? ["Синхронізувати", "Лише додати", "Назад"] : ["Синхронізувати", "Назад"];
            var choice = await PixelDialog.Choose(this, menuBlurBitmap, "Синхронізувати ігри?", DescribeSync(plans), options);
            if (choice < 0 || choice == options.Length - 1) { status.Text = "Нічого не змінено."; return; }

            status.Text = "Підготовка… Назад зупиняє копіювання.";
            await Task.Run(() =>
            {
                using var remote = new SmbFiles(connection);
                LibrarySync.Apply(remote, plans, hasExtra && choice == 0, root, package, p => RunOnUiThread(() =>
                {
                    if (romCopyCancellation == cancellation)
                        status.Text = $"{p.Done} з {p.Total} · {p.File} · {p.Bytes / 1024} / {p.Size / 1024} КБ";
                }), cancellation.Token);
            });
            status.Text = "Готую фони меню…";
            await TryPrepareMenuBackgrounds(root);
            changed = true;
            status.Text = "Готово. Ігри на ТВ оновлено.";
        }
        catch (System.OperationCanceledException) { status.Text = "Зупинено. Старі файли не видалено."; }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Library: " + (ex is SmbUserException smb ? smb.Diagnostic : ex.GetType().Name));
            status.Text = ex is SmbUserException ? ex.Message : "Помилка синхронізації. Перевір місце й доступ до папки.";
        }
        finally
        {
            romCopyCancellation = null;
            cancellation.Dispose();
            button.Enabled = true;
        }

        // A running RetroArch keeps the old playlist in memory until it restarts.
        if (!changed || IsDestroyed || !config.Valid || !File.Exists(config.FullPath)) return;
        if (await PixelDialog.Confirm(this, menuBlurBitmap, "Готово. Відкрити RetroArch?",
            "Якщо RetroArch уже відкритий, він перезапуститься, щоб показати новий список. Незбережений прогрес гри зникне.",
            "Відкрити", "Пізніше") && !OpenRetroArchSetupIfNeeded())
            RestartRetroArch(config.FullPath, File.ReadAllBytes(config.FullPath));
    }

    static string DescribeSync(List<PlatformPlan> plans)
    {
        var text = new System.Text.StringBuilder();
        foreach (var plan in plans)
        {
            text.Append(plan.Platform).Append(": ");
            if (plan.Empty) { text.AppendLine("без змін"); continue; }
            text.AppendLine($"нових ігор {plan.Games.Count}, обкладинок {plan.Covers.Count}, зайвих на ТВ {plan.Extra.Count}");
            if (plan.PlaylistChanges) text.AppendLine("Список у RetroArch буде оновлено.");
        }
        var extra = plans.SelectMany(p => p.Extra.Select(f => p.Platform + "/" + Path.GetRelativePath(p.Folder, f))).ToList();
        if (extra.Count == 0) return text.ToString();
        text.AppendLine().AppendLine("«Синхронізувати» видалить із ТВ ігри, яких немає на SMB. Збереження лишаться, але гра з новою назвою старих не побачить.")
            .AppendLine().AppendLine("Зайві (вгору, щоб гортати):");
        foreach (var name in extra) text.AppendLine(name);
        return text.ToString();
    }
}
