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
        Show("Копіюю фони й шрифт…");
        string message;
        try
        {
            var result = await Task.Run(async () =>
            {
                CopyMenuAssets(root, cancellation.Token);
                return await ThumbnailService.Download(root, p => RunOnUiThread(() =>
                {
                    if (resourceCancellation == cancellation) Show($"Обкладинки {p.Done} з {p.Total} · {p.Game}");
                }), cancellation.Token);
            });
            message = result.Downloaded + result.Skipped + result.Missing == 0
                ? "Фони й шрифт скопійовано. У плейлистах RetroArch ще немає ігор."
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

    // RetroArch shows wallpapers/<playlist name>.png while that playlist is open. The config points to the font.
    void CopyMenuAssets(string root, CancellationToken cancellation)
    {
        void Copy(string asset, string folder, string name)
        {
            cancellation.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(root, folder));
            var target = Path.Combine(root, folder, name);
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
        foreach (var asset in new[] { "Fonts/BoldPixels.ttf", "Fonts/LICENSE-BoldPixels.txt" }) Copy(asset, "fonts", Path.GetFileName(asset));
        foreach (var asset in homeBackgrounds) Copy(asset, "wallpapers", Path.GetFileName(asset));
        var order = 0;
        foreach (var playlist in ThumbnailService.ReadPlaylists(root).Select(p => Path.GetFileNameWithoutExtension(p)!).Order(StringComparer.Ordinal))
        {
            var index = ConsoleBackgrounds.TryGetValue(playlist, out var chosen) ? chosen : order++ % (homeBackgrounds.Length - 1) + 1;
            Copy(homeBackgrounds[index], "wallpapers", playlist + ".png");
        }
    }
}
