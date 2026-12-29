using Android.Widget;

namespace RetroArchSync;

public partial class MainActivity
{
    CancellationTokenSource? resourceCancellation;

    // Backgrounds for the consoles used most often. Other playlists get one by their order.
    static readonly Dictionary<string, int> ConsoleBackgrounds = new()
    {
        ["Nintendo - Nintendo Entertainment System"] = 3,
        ["Nintendo - Super Nintendo Entertainment System"] = 9,
        ["Sega - Mega Drive - Genesis"] = 10,
        ["Sony - PlayStation"] = 7
    };

    async Task CopyResources()
    {
        if (resourceCancellation != null) return;
        // The config folder is RetroArch/config, so its parent is the RetroArch folder.
        var root = Path.GetDirectoryName(preferences.LoadDestination().NormalizedDirectory);
        if (string.IsNullOrEmpty(root) || !HasDirectConfigAccess())
        {
            Toast.MakeText(this, "Надай доступ до папки в налаштуваннях SMB.", ToastLength.Long)?.Show();
            return;
        }
        var cancellation = new CancellationTokenSource();
        resourceCancellation = cancellation;
        void Show(string text) { if (homeStatus != null) homeStatus.Text = text; }
        Show("Копіюю фони…");
        string message;
        try
        {
            var result = await Task.Run(async () =>
            {
                CopyBackgrounds(root, cancellation.Token);
                return await ThumbnailService.Download(root, p => RunOnUiThread(() =>
                {
                    if (resourceCancellation == cancellation) Show($"Обкладинки {p.Done} з {p.Total} · {p.Game}");
                }), cancellation.Token);
            });
            message = result.Downloaded + result.Skipped + result.Missing == 0
                ? "Фони скопійовано. У плейлистах RetroArch ще немає ігор."
                : $"Готово. Нових обкладинок {result.Downloaded}, уже були {result.Skipped}, не знайдено {result.Missing}.";
        }
        catch (System.OperationCanceledException) when (cancellation.IsCancellationRequested) { message = "Копіювання зупинено."; }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Resources: " + ex.GetType().Name);
            message = ex is HttpRequestException or System.OperationCanceledException
                ? "GitHub не відповідає. Перевір інтернет і спробуй ще раз."
                : "Не вдалося скопіювати ресурси. Перевір місце й доступ до папки.";
        }
        resourceCancellation = null;
        cancellation.Dispose();
        if (IsDestroyed) return;
        Show(message);
        Toast.MakeText(this, message, ToastLength.Long)?.Show();
    }

    // RetroArch shows wallpapers/<playlist name>.png while that playlist is open.
    void CopyBackgrounds(string root, CancellationToken cancellation)
    {
        var folder = Path.Combine(root, "wallpapers");
        Directory.CreateDirectory(folder);
        void Copy(string asset, string name)
        {
            cancellation.ThrowIfCancellationRequested();
            var target = Path.Combine(folder, name);
            if (File.Exists(target)) return;
            var temporary = target + ".partial";
            try
            {
                using (var input = Assets!.Open(asset))
                using (var output = File.Create(temporary)) input.CopyTo(output);
                File.Move(temporary, target, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        foreach (var asset in homeBackgrounds) Copy(asset, Path.GetFileName(asset));
        foreach (var (asset, name) in PlaylistBackgrounds(root)) Copy(asset, name);
        PrepareMenuBackgrounds(root, cancellation);
    }

    IEnumerable<(string Asset, string Name)> PlaylistBackgrounds(string root)
    {
        var order = 0;
        foreach (var playlist in ThumbnailService.ReadPlaylists(root).Select(p => Path.GetFileNameWithoutExtension(p)!).Order(StringComparer.Ordinal))
        {
            var index = ConsoleBackgrounds.TryGetValue(playlist, out var chosen) ? chosen : order++ % (homeBackgrounds.Length - 1) + 1;
            yield return (homeBackgrounds[index], playlist + ".png");
        }
    }

    // RetroArch blends a dimmed wallpaper with the running game, so the game shows through the menu text.
    // Pictures that are already dark can be drawn opaque and keep the text readable.
    void PrepareMenuBackgrounds(string root, CancellationToken cancellation)
    {
        var folder = Path.Combine(root, "wallpapers-dark");
        Directory.CreateDirectory(folder);
        foreach (var (asset, name) in PlaylistBackgrounds(root).Prepend((homeBackgrounds[1], Path.GetFileName(homeBackgrounds[1]))))
        {
            cancellation.ThrowIfCancellationRequested();
            var target = Path.Combine(folder, name);
            if (File.Exists(target)) continue;
            using var input = Assets!.Open(asset);
            using var source = Android.Graphics.BitmapFactory.DecodeStream(input) ?? throw new IOException("Не вдалося прочитати фон.");
            using var dark = Android.Graphics.Bitmap.CreateBitmap(source.Width, source.Height, Android.Graphics.Bitmap.Config.Argb8888!)!;
            using (var canvas = new Android.Graphics.Canvas(dark))
            using (var paint = new Android.Graphics.Paint())
            {
                // 115 of 255 is the brightness the menu had before.
                paint.SetColorFilter(new Android.Graphics.LightingColorFilter(Android.Graphics.Color.Rgb(115, 115, 115), 0));
                canvas.DrawBitmap(source, 0, 0, paint);
            }
            var temporary = target + ".partial";
            try
            {
                using (var output = File.Create(temporary))
                    if (!dark.Compress(Android.Graphics.Bitmap.CompressFormat.Png!, 100, output)) throw new IOException("Не вдалося записати фон.");
                File.Move(temporary, target, true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
                source.Recycle();
                dark.Recycle();
            }
        }
    }

    // The config points to these pictures. Without them RetroArch still works, so a failure is only logged.
    Task TryPrepareMenuBackgrounds(string? root) => Task.Run(() =>
    {
        if (string.IsNullOrEmpty(root)) return;
        try { PrepareMenuBackgrounds(root, CancellationToken.None); }
        catch (Exception ex) { Android.Util.Log.Warn("RetroArchSync", "Menu backgrounds: " + ex.GetType().Name); }
    });
}
