using Android.App;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using Path = System.IO.Path;

namespace RetroArchSync;

public partial class MainActivity
{
    bool browserVisible;
    bool browserSelectFile;
    string? browserPath;
    readonly Dictionary<string, View> browserFocusViews = new();

    IEnumerable<string> BrowserVolumes()
    {
        var volumes = new HashSet<string>(StringComparer.Ordinal) { "/storage/emulated/0" };
        foreach (var directory in GetExternalFilesDirs(null) ?? Array.Empty<Java.IO.File>())
        {
            var path = directory?.AbsolutePath;
            if (path == null) continue;
            var marker = path.IndexOf("/Android/", StringComparison.Ordinal);
            if (marker > 0) volumes.Add(path[..marker]);
        }
        return volumes.Where(Directory.Exists);
    }

    void BrowseConfigDirectory()
    {
        browserSelectFile = false;
        ShowBrowser(null);
    }

    int smbBrowseVersion;

    async Task BrowseSmb(string directory)
    {
        var connection = preferences.LoadSmb();
        if (string.IsNullOrWhiteSpace(connection.Host) || string.IsNullOrWhiteSpace(connection.Share)
            || !System.Net.IPAddress.TryParse(connection.Host, out _))
        {
            Toast.MakeText(this, "Вкажи IP і SMB-ресурс.", ToastLength.Long)?.Show();
            return;
        }
        var version = ++smbBrowseVersion;
        try
        {
            var entries = await Task.Run(() => SmbClientService.ListDirectory(connection, directory));
            if (version == smbBrowseVersion && settingsVisible)
                ShowBrowser(directory, remoteEntries: entries);
        }
        catch (Exception ex)
        {
            if (version != smbBrowseVersion) return;
            Toast.MakeText(this, ex is SmbUserException ? ex.Message : "Не вдалося відкрити папку SMB.", ToastLength.Long)?.Show();
        }
    }

    void ShowBrowser(string? directory, string? focusPath = null, List<(string Name, bool Folder)>? remoteEntries = null)
    {
        browserVisible = true;
        browserPath = directory;
        browserFocusViews.Clear();
        var savedFocus = preferences.GetFocus("browser:" + (directory ?? "root"));
        var root = NewLayeredScreen(homeBackgrounds[backgroundIndex]);
        var panel = new FrameLayout(this) { Background = PixelPanel(Color.Rgb(13, 25, 44), Color.Rgb(99, 147, 185)) };
        Place(root, panel, .04f, .035f, .92f, .93f);
        var width = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var height = Resources?.DisplayMetrics?.HeightPixels ?? 1;
        var title = new PixelTextView(this, romDirectoryBrowsing ? "Папка призначення ROM" : browserSelectFile ? "Вибір конфіга" : "Вибір папки", Color.Rgb(255, 250, 235), (int)(width * .039f));
        Place(root, title, .065f, .055f, .7f, .065f);
        var breadcrumb = new PixelTextView(this, remoteEntries != null ? preferences.LoadSmb().Share + "/" + directory : directory ?? "Сховища", Color.Rgb(135, 244, 189), (int)(width * .024f));
        breadcrumb.Ellipsize = TextUtils.TruncateAt.Middle;
        Place(root, breadcrumb, .065f, .125f, .87f, .06f);

        var scroll = new ScrollView(this) { FillViewport = false, VerticalScrollBarEnabled = true };
        var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
        scroll.AddView(list);
        Place(root, scroll, .065f, .205f, .63f, .65f);
        var entries = new List<(string Name, string Path, bool Folder)>();
        try
        {
            if (remoteEntries != null)
            {
                if (!string.IsNullOrEmpty(directory)) entries.Add(("..", "..", true));
                foreach (var item in remoteEntries.Where(e => e.Folder || e.Name.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(e => e.Folder).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
                    entries.Add((item.Name, string.IsNullOrEmpty(directory) ? item.Name : directory + "/" + item.Name, item.Folder));
            }
            else if (directory == null)
            {
                foreach (var volume in BrowserVolumes())
                    entries.Add((volume == "/storage/emulated/0" ? "Внутрішня пам’ять" : "Носій " + Path.GetFileName(volume), volume, true));
            }
            else
            {
                entries.Add(("..", "..", true));
                entries.AddRange(Directory.GetDirectories(directory).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .Select(p => (Path.GetFileName(p), p, true)));
                if (browserSelectFile)
                    entries.AddRange(Directory.GetFiles(directory).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                        .Where(p => p.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                        .Select(p => (Path.GetFileName(p), p, false)));
            }
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Browser: " + ex.GetType().Name);
            entries.Clear();
        }

        View? first = null;
        View? requested = null;
        foreach (var entry in entries)
        {
            var selectable = entry.Folder || browserSelectFile;
            var row = new FrameLayout(this) { Focusable = selectable, Clickable = selectable, ContentDescription = entry.Name };
            row.Id = View.GenerateViewId();
            row.Background = PixelPanel(Color.Rgb(22, 38, 61), Color.Rgb(43, 65, 88));
            var icon = new BrowserFileIcon(this, entry.Folder);
            var iconSize = (int)(width * .027f);
            var iconParams = new FrameLayout.LayoutParams(iconSize, iconSize, GravityFlags.Left | GravityFlags.CenterVertical);
            iconParams.LeftMargin = (int)(width * .012f);
            row.AddView(icon, iconParams);
            var label = new PixelTextView(this, entry.Name, entry.Folder ? Color.White : Color.Rgb(151, 174, 196), (int)(width * .024f));
            label.Ellipsize = TextUtils.TruncateAt.End;
            var labelParams = new FrameLayout.LayoutParams(-1, -1);
            labelParams.LeftMargin = (int)(width * .052f);
            labelParams.RightMargin = (int)(width * .012f);
            row.AddView(label, labelParams);
            if (selectable)
            {
                TrackBrowserFocus(row, entry.Path);
                row.FocusChange += (_, e) => row.Background = PixelPanel(
                    e.HasFocus ? Color.Rgb(34, 67, 83) : Color.Rgb(22, 38, 61),
                    e.HasFocus ? Cyan : Color.Rgb(43, 65, 88));
                row.Click += (_, _) =>
                {
                    if (remoteEntries != null)
                    {
                        if (entry.Path == "..") BrowserBack();
                        else if (entry.Folder) _ = BrowseSmb(entry.Path);
                        else
                        {
                            preferences.SaveSmb(preferences.LoadSmb() with { Path = entry.Path });
                            CloseBrowser();
                        }
                    }
                    else if (entry.Path == "..") BrowserBack();
                    else if (entry.Folder) ShowBrowser(entry.Path);
                    else
                    {
                        preferences.SaveDestinationFile(Path.GetDirectoryName(entry.Path)!, Path.GetFileName(entry.Path));
                        Toast.MakeText(this, "Конфіг вибрано.", ToastLength.Short)?.Show();
                        CloseBrowser();
                    }
                };
                first ??= row;
                if (entry.Path == focusPath) requested = row;
            }
            var lp = new LinearLayout.LayoutParams(-1, (int)(height * .062f));
            lp.BottomMargin = Dp(3);
            list.AddView(row, lp);
        }
        if (entries.Count == 0)
        {
            var empty = new PixelTextView(this, "Папка порожня або недоступна", Color.Rgb(151, 174, 196), (int)(width * .022f));
            list.AddView(empty, new LinearLayout.LayoutParams(-1, (int)(height * .07f)));
        }

        BrowserAction(root, "Корінь", .72f, .205f, () =>
        {
            if (remoteEntries != null) _ = BrowseSmb("");
            else ShowBrowser(null);
        }, remoteEntries != null ? !string.IsNullOrEmpty(directory) : directory != null);
        BrowserAction(root, "Вибрати", .72f, .335f, () =>
        {
            if (browserPath == null) return;
            SelectConfigDirectory(browserPath);
            CloseBrowser();
        }, directory != null && !browserSelectFile);
        var cancel = BrowserAction(root, "Скасувати", .72f, .465f, CloseBrowser, true);
        var hint = new PixelTextView(this, "OK або A  відкрити     Назад або B  попередня папка", Color.Rgb(151, 174, 196), (int)(width * .019f));
        Place(root, hint, .065f, .875f, .85f, .055f);
        preferredFocus = requested ?? (savedFocus != null && browserFocusViews.TryGetValue(savedFocus, out var saved) ? saved : null)
            ?? first ?? cancel;
        ShowLayeredScreen(root);
        preferredFocus.Post(() => preferredFocus?.RequestFocus());
    }

    FrameLayout BrowserAction(FrameLayout root, string title, float x, float y, Action action, bool enabled)
    {
        var width = Resources?.DisplayMetrics?.WidthPixels ?? 1;
        var button = new FrameLayout(this) { Focusable = enabled, Clickable = enabled, Enabled = enabled, ContentDescription = title };
        void Style(bool focused) => button.Background = PixelPanel(
            focused ? Color.Rgb(34, 67, 83) : Color.Rgb(22, 38, 61),
            focused ? Cyan : Color.Rgb(99, 147, 185));
        Style(false);
        button.Alpha = enabled ? 1f : .4f;
        var text = new PixelTextView(this, title, Color.Rgb(255, 250, 235), (int)(width * .023f)) { Gravity = GravityFlags.Center };
        button.AddView(text, new FrameLayout.LayoutParams(-1, -1));
        button.FocusChange += (_, e) => Style(e.HasFocus);
        if (enabled) TrackBrowserFocus(button, "action:" + title);
        button.Click += (_, _) => { PlayTone(Android.Media.Tone.PropBeep2, 65); action(); };
        Place(root, button, x, y, .215f, .10f);
        return button;
    }

    void TrackBrowserFocus(View view, string key)
    {
        browserFocusViews[key] = view;
        var screen = "browser:" + (browserPath ?? "root");
        view.FocusChange += (_, e) =>
        {
            if (!e.HasFocus) return;
            preferredFocus = view;
            preferences.SaveFocus(screen, key);
        };
    }

    void BrowserBack()
    {
        if (browserPath == null) { CloseBrowser(); return; }
        var current = browserPath;
        if (browserSelectFile)
        {
            if (current.Length == 0) CloseBrowser();
            else
            {
                var slash = current.LastIndexOf('/');
                _ = BrowseSmb(slash < 0 ? "" : current[..slash]);
            }
            return;
        }
        if (BrowserVolumes().Contains(current)) { ShowBrowser(null, current); return; }
        var parent = Directory.GetParent(current)?.FullName;
        if (parent == null || !BrowserVolumes().Any(v => parent == v || parent.StartsWith(v + "/", StringComparison.Ordinal)))
            ShowBrowser(null, current);
        else ShowBrowser(parent, current);
    }

    void CloseBrowser()
    {
        smbBrowseVersion++;
        browserVisible = false;
        browserPath = null;
        if (romDirectoryBrowsing)
        {
            romDirectoryBrowsing = false;
            if (romDirectoryChosen || romPickerFromPlatforms) _ = ShowRomPlatforms();
            else BuildHome();
            return;
        }
        BuildSmbSettings();
    }

    void CreateBrowserFolder()
    {
        if (browserPath == null) return;
        var parent = browserPath;
        var input = new EditText(this) { Hint = "Назва папки" };
        input.SetSingleLine(true);
        var dialog = new AlertDialog.Builder(this);
        dialog.SetTitle("Нова папка");
        dialog.SetView(input);
        dialog.SetPositiveButton("Створити", (_, _) =>
        {
            var name = input.Text?.Trim() ?? "";
            if (name.Length == 0 || name is "." or ".." || name.Contains('/') || name.Contains('\\'))
            {
                Toast.MakeText(this, "Некоректна назва папки.", ToastLength.Short)?.Show();
                return;
            }
            try
            {
                var path = Path.Combine(parent, name);
                if (Directory.Exists(path)) throw new IOException("Folder already exists");
                Directory.CreateDirectory(path);
                ShowBrowser(parent, path);
            }
            catch (Exception)
            {
                Toast.MakeText(this, "Не вдалося створити папку.", ToastLength.Long)?.Show();
            }
        });
        dialog.SetNegativeButton("Скасувати", (_, _) => { });
        dialog.Show();
    }

    sealed class BrowserFileIcon : View
    {
        readonly bool folder;
        readonly Paint paint = new() { AntiAlias = false };
        public BrowserFileIcon(Android.Content.Context context, bool folder) : base(context) => this.folder = folder;
        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float w = Width, h = Height;
            paint.Color = folder ? Color.Rgb(220, 157, 55) : Color.Rgb(116, 149, 180);
            if (folder)
            {
                canvas.DrawRect(0, h * .15f, w * .48f, h * .42f, paint);
                canvas.DrawRect(0, h * .32f, w, h * .88f, paint);
                paint.Color = Color.Rgb(255, 203, 91);
                canvas.DrawRect(w * .06f, h * .37f, w * .94f, h * .48f, paint);
            }
            else canvas.DrawRect(w * .22f, h * .08f, w * .78f, h * .92f, paint);
        }
    }
}
