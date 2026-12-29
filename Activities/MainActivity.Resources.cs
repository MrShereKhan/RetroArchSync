using Android.Widget;

namespace RetroArchSync;

public partial class MainActivity
{
    CancellationTokenSource? resourceCancellation;
    bool resourcePrompt;

    async Task DownloadCovers()
    {
        if (resourceCancellation != null) return;
        // The config folder is RetroArch/config, so its parent is the RetroArch folder.
        var root = Path.GetDirectoryName(preferences.LoadDestination().NormalizedDirectory);
        if (string.IsNullOrEmpty(root) || !HasDirectConfigAccess())
        {
            Toast.MakeText(this, "Надай доступ до папки в налаштуваннях SMB.", ToastLength.Long)?.Show();
            return;
        }
        if (resourcePrompt) return;
        resourcePrompt = true;
        try
        {
            if (!await PixelDialog.Confirm(this, menuBlurBitmap, "Завантажити обкладинки?",
                "Апка знайде на GitHub обкладинки для ігор, у яких їх ще немає. Обкладинки, що вже є на ТВ, не зміняться.\n\nКнопка «Назад» зупиняє завантаження.",
                "Завантажити", "Скасувати")) return;
        }
        finally { resourcePrompt = false; }
        if (IsDestroyed || resourceCancellation != null) return;
        var cancellation = new CancellationTokenSource();
        resourceCancellation = cancellation;
        void Show(string text) { if (homeStatus != null) homeStatus.Text = text; }
        Show("Шукаю обкладинки…");
        string message;
        try
        {
            var result = await Task.Run(() => ThumbnailService.Download(root, p => RunOnUiThread(() =>
            {
                if (resourceCancellation == cancellation) Show($"Обкладинки {p.Done} з {p.Total} · {p.Game}");
            }), cancellation.Token));
            message = result.Downloaded + result.Skipped + result.Missing == 0
                ? "У плейлистах RetroArch ще немає ігор."
                : $"Готово. Нових обкладинок {result.Downloaded}, уже були {result.Skipped}, не знайдено {result.Missing}.";
        }
        catch (System.OperationCanceledException) when (cancellation.IsCancellationRequested) { message = "Завантаження зупинено."; }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Resources: " + ex.GetType().Name);
            message = ex is HttpRequestException or System.OperationCanceledException
                ? "GitHub не відповідає. Перевір інтернет і спробуй ще раз."
                : "Не вдалося зберегти обкладинки. Перевір місце й доступ до папки.";
        }
        resourceCancellation = null;
        cancellation.Dispose();
        if (IsDestroyed) return;
        Show(message);
        Toast.MakeText(this, message, ToastLength.Long)?.Show();
    }
}
