using Android.Graphics;
using Android.Views;
using Android.Widget;
using Path = System.IO.Path;

namespace RetroArchSync;

public partial class MainActivity
{
    const int GameRestartWindowMs = 4_000;

    GameShelfView? gameView;
    List<GameShelf> gameShelves = [];
    int gameShelfIndex, gameScreenVersion;
    bool gamesLoading, gameStarting;

    // What this app opened in RetroArch last: a game, "" for its menu, null for nothing.
    string? openedInRetroArch;
    Game? pendingGame;
    long gameRequestedAt;

    string? RetroArchRoot => Path.GetDirectoryName(preferences.LoadDestination().NormalizedDirectory);

    async Task OpenGames()
    {
        if (gamesLoading || gameView != null) return;
        gamesLoading = true;
        try
        {
            var root = RetroArchRoot;
            var shelves = string.IsNullOrEmpty(root) ? [] : await Task.Run(() => GameLibrary.Load(root));
            if (IsDestroyed || mainControls.Count != HomeControls) return;
            if (shelves.Count == 0)
            {
                Toast.MakeText(this, "На ТВ ще немає ігор. Натисни «Синхронізувати ігри».", ToastLength.Long)?.Show();
                return;
            }
            gameShelves = shelves;
            var last = preferences.GetFocus("game");
            var shelf = Math.Max(0, shelves.FindIndex(s => s.Games.Any(g => g.Path == last)));
            var background = await LoadGameBackground(shelves[shelf].System);
            if (IsDestroyed || mainControls.Count != HomeControls) { background?.Recycle(); return; }

            gameShelfIndex = shelf;
            gameScreenVersion++;
            mainControls.Clear();
            homeStatus = null;
            gameView = new GameShelfView(this);
            gameView.Show(shelves[shelf], LastGame(shelves[shelf]), background, shelves.Count > 1);
            preferredFocus = gameView;
            ShowLayeredScreen(gameView);
            gameView.RequestFocus();
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Games: " + ex.GetType().Name);
            Toast.MakeText(this, "Не вдалося прочитати список ігор.", ToastLength.Long)?.Show();
        }
        finally { gamesLoading = false; }
    }

    void CloseGames()
    {
        if (gameView is not { } view) return;
        gameView = null;
        BuildHome();
        view.Release();
    }

    int LastGame(GameShelf shelf)
    {
        var last = preferences.GetFocus("game." + shelf.System);
        return Math.Max(0, shelf.Games.FindIndex(g => g.Path == last));
    }

    Task<Bitmap?> LoadGameBackground(string system)
    {
        var asset = homeBackgrounds[ConsoleBackgrounds.TryGetValue(system, out var index) ? index : 1];
        return Task.Run(() =>
        {
            using var stream = Assets!.Open(asset);
            return BitmapFactory.DecodeStream(stream);
        });
    }

    bool HandleGamesKey(KeyEvent e)
    {
        if (gameView is not { } view) return false;
        int step = 0, console = 0;
        switch (e.KeyCode)
        {
            case Keycode.DpadLeft: step = -1; break;
            case Keycode.DpadRight: step = 1; break;
            // The remote has no L and R, so Up and Down change the console as well.
            case Keycode.PageUp or Keycode.DpadUp: console = -1; break;
            case Keycode.PageDown or Keycode.DpadDown: console = 1; break;
            case Keycode.DpadCenter or Keycode.Enter or Keycode.NumpadEnter: break;
            default: return base.DispatchKeyEvent(e);
        }
        if (e.Action != KeyEventActions.Down || gameStarting) return true;
        if (step != 0)
        {
            if (view.Move(step, wrap: e.RepeatCount == 0)) PlayTone(Android.Media.Tone.PropBeep, 45);
        }
        else if (e.RepeatCount > 0) return true;
        else if (console != 0) _ = ChangeConsole(console);
        else
        {
            PlayTone(Android.Media.Tone.PropBeep2, 65);
            _ = PlayGame(view.CurrentGame);
        }
        return true;
    }

    async Task ChangeConsole(int direction)
    {
        if (gameShelves.Count < 2 || gameView is not { } view) return;
        RememberGame(view.CurrentGame);
        gameShelfIndex = (gameShelfIndex + direction + gameShelves.Count) % gameShelves.Count;
        var shelf = gameShelves[gameShelfIndex];
        var version = ++gameScreenVersion;
        try
        {
            var background = await LoadGameBackground(shelf.System);
            if (gameView != view || version != gameScreenVersion) { background?.Recycle(); return; }
            view.Show(shelf, LastGame(shelf), background, true);
            PlayTone(Android.Media.Tone.PropBeep, 45);
        }
        catch (Exception ex) { Android.Util.Log.Warn("RetroArchSync", "Console: " + ex.GetType().Name); }
    }

    void RememberGame(Game game)
    {
        preferences.SaveFocus("game", game.Path);
        preferences.SaveFocus("game." + gameShelves[gameShelfIndex].System, game.Path);
    }

    async Task PlayGame(Game game)
    {
        if (gameStarting) return;
        gameStarting = true;
        try
        {
            RememberGame(game);
            var config = preferences.LoadDestination();
            if (!config.Valid || !File.Exists(config.FullPath))
            {
                Toast.MakeText(this, "На ТВ ще немає конфіга. Натисни «Оновити конфіг».", ToastLength.Long)?.Show();
                return;
            }
            // The app cannot see whether RetroArch is still open, so it asks before another game may be closed.
            if (openedInRetroArch != null && openedInRetroArch != game.Path && !await PixelDialog.Confirm(this, menuBlurBitmap,
                "Запустити " + game.Title + "?",
                "Якщо в RetroArch ще відкрита інша гра, вона закриється. Незбережений прогрес зникне.", "Грати", "Скасувати")) return;
            if (OpenRetroArchSetupIfNeeded()) return;
            if (!LaunchRetroArch(config.FullPath, game: game)) return;
            openedInRetroArch = game.Path;
            pendingGame = game;
            gameRequestedAt = Environment.TickCount64;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("RetroArchSync", "Play: " + ex.GetType().Name);
            Toast.MakeText(this, "Не вдалося запустити гру.", ToastLength.Long)?.Show();
        }
        finally { gameStarting = false; }
    }

    // A running RetroArch exits when it gets another game, and this screen returns: ask for the game again.
    void ContinueGame()
    {
        if (pendingGame is not { } game) return;
        pendingGame = null;
        if (Environment.TickCount64 - gameRequestedAt > GameRestartWindowMs) return;
        Window?.DecorView?.PostDelayed(() =>
        {
            if (!IsDestroyed) LaunchRetroArch(preferences.LoadDestination().FullPath, game: game);
        }, 800);
    }
}
