using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;

namespace RetroArchSync;

// A confirmation window drawn with the same panel, font and buttons as the menus.
static class PixelDialog
{
    const float PanelX = .19f, PanelY = .22f, PanelWidth = .62f, PanelHeight = .56f;

    public static Task<bool> Confirm(Context context, Bitmap? backdrop, string title, string message, string accept, string cancel)
    {
        var answer = new TaskCompletionSource<bool>();
        var metrics = context.Resources!.DisplayMetrics!;
        int screenWidth = metrics.WidthPixels, screenHeight = metrics.HeightPixels;
        int Size(float part) => Math.Max(8, (int)(screenWidth * part) / 8 * 8);

        var dialog = new Dialog(context, Android.Resource.Style.ThemeTranslucentNoTitleBarFullScreen);
        var root = new FrameLayout(context);
        root.SetBackgroundColor(Color.Argb(170, 5, 10, 20));

        var panel = new FrameLayout(context);
        var panelLayout = new FrameLayout.LayoutParams((int)(screenWidth * PanelWidth), (int)(screenHeight * PanelHeight))
        {
            LeftMargin = (int)(screenWidth * PanelX),
            TopMargin = (int)(screenHeight * PanelY)
        };
        root.AddView(panel, panelLayout);
        panel.AddView(new PixelMenuButton.ButtonSurface(context, backdrop, PanelX, PanelY, PanelWidth, PanelHeight),
            new FrameLayout.LayoutParams(-1, -1));

        var content = new LinearLayout(context) { Orientation = Orientation.Vertical };
        int padding = (int)(screenWidth * .03f);
        content.SetPadding(padding, padding, padding, padding);
        panel.AddView(content, new FrameLayout.LayoutParams(-1, -1));

        content.AddView(new PixelTextView(context, title, Color.Rgb(255, 250, 235), Size(.034f)),
            new LinearLayout.LayoutParams(-1, (int)(screenWidth * .042f)));
        var text = new PixelTextView(context, message, Color.Rgb(197, 232, 250), Size(.021f));
        text.SetSingleLine(false);
        text.SetLineSpacing(0, 1.15f);
        content.AddView(text, new LinearLayout.LayoutParams(-1, 0, 1));

        var buttons = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        content.AddView(buttons, new LinearLayout.LayoutParams(-1, (int)(screenWidth * .05f)));
        FrameLayout AddButton(string label, bool result)
        {
            var button = new FrameLayout(context) { Focusable = true, Clickable = true, ContentDescription = label };
            var surface = new PixelMenuButton.ButtonSurface(context, null, 0, 0, 1, 1);
            button.AddView(surface, new FrameLayout.LayoutParams(-1, -1));
            button.AddView(new PixelTextView(context, label, Color.Rgb(255, 250, 235), Size(.025f)) { Gravity = GravityFlags.Center },
                new FrameLayout.LayoutParams(-1, -1));
            button.FocusChange += (_, e) => surface.SetFocused(e.HasFocus);
            button.Click += (_, _) => { answer.TrySetResult(result); dialog.Dismiss(); };
            var layout = new LinearLayout.LayoutParams(0, -1, 1);
            if (buttons.ChildCount > 0) layout.LeftMargin = (int)(screenWidth * .015f);
            buttons.AddView(button, layout);
            return button;
        }
        var acceptButton = AddButton(accept, true);
        AddButton(cancel, false);

        dialog.SetContentView(root);
        dialog.DismissEvent += (_, _) => answer.TrySetResult(false);
        dialog.Show();
        acceptButton.RequestFocus();
        return answer.Task;
    }
}
