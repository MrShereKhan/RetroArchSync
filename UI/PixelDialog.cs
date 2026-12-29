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

    public static async Task<bool> Confirm(Context context, Bitmap? backdrop, string title, string message, string accept, string cancel) =>
        await Choose(context, backdrop, title, message, accept, cancel) == 0;

    const float ListY = .12f, ListHeight = .76f;

    // A window with a vertical list. Returns the index of the chosen row, or -1 when it was closed with Back.
    public static Task<int> Pick(Context context, Bitmap? backdrop, string title, string[] items, int selected)
    {
        var answer = new TaskCompletionSource<int>();
        var metrics = context.Resources!.DisplayMetrics!;
        int screenWidth = metrics.WidthPixels, screenHeight = metrics.HeightPixels;
        int Size(float part) => Math.Max(8, (int)(screenWidth * part) / 8 * 8);

        var dialog = new GamepadDialog(context, Android.Resource.Style.ThemeTranslucentNoTitleBarFullScreen);
        var root = new FrameLayout(context);
        root.SetBackgroundColor(Color.Argb(170, 5, 10, 20));
        var panel = new FrameLayout(context);
        root.AddView(panel, new FrameLayout.LayoutParams((int)(screenWidth * PanelWidth), (int)(screenHeight * ListHeight))
        {
            LeftMargin = (int)(screenWidth * PanelX),
            TopMargin = (int)(screenHeight * ListY)
        });
        panel.AddView(new PixelMenuButton.ButtonSurface(context, backdrop, PanelX, ListY, PanelWidth, ListHeight),
            new FrameLayout.LayoutParams(-1, -1));

        var content = new LinearLayout(context) { Orientation = Orientation.Vertical };
        int padding = (int)(screenWidth * .03f);
        content.SetPadding(padding, padding, padding, padding);
        panel.AddView(content, new FrameLayout.LayoutParams(-1, -1));
        content.AddView(new PixelTextView(context, title, Color.Rgb(255, 250, 235), Size(.034f)),
            new LinearLayout.LayoutParams(-1, (int)(screenWidth * .05f)));
        var scroll = new ScrollView(context) { VerticalScrollBarEnabled = true, ScrollbarFadingEnabled = false };
        var list = new LinearLayout(context) { Orientation = Orientation.Vertical };
        scroll.AddView(list, new FrameLayout.LayoutParams(-1, -2));
        content.AddView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        content.AddView(new PixelTextView(context, "OK або A  вибрати     Назад або B  скасувати", Color.Rgb(197, 232, 250), Size(.019f)) { Gravity = GravityFlags.Bottom },
            new LinearLayout.LayoutParams(-1, (int)(screenWidth * .03f)));

        View? focus = null;
        for (var i = 0; i < items.Length; i++)
        {
            var result = i;
            var row = new FrameLayout(context) { Focusable = true, Clickable = true, ContentDescription = items[i] };
            var surface = new PixelMenuButton.ButtonSurface(context, null, 0, 0, 1, 1);
            row.AddView(surface, new FrameLayout.LayoutParams(-1, -1));
            var text = new PixelTextView(context, items[i], Color.Rgb(255, 250, 235), Size(.025f)) { Gravity = GravityFlags.CenterVertical, Ellipsize = Android.Text.TextUtils.TruncateAt.End };
            row.AddView(text, new FrameLayout.LayoutParams(-1, -1) { LeftMargin = (int)(screenWidth * .015f), RightMargin = (int)(screenWidth * .015f) });
            row.FocusChange += (_, e) => surface.SetFocused(e.HasFocus);
            row.Click += (_, _) => { answer.TrySetResult(result); dialog.Dismiss(); };
            list.AddView(row, new LinearLayout.LayoutParams(-1, (int)(screenWidth * .042f)) { BottomMargin = (int)(screenWidth * .004f), RightMargin = (int)(screenWidth * .01f) });
            if (i == selected) focus = row;
        }

        dialog.SetContentView(root);
        dialog.DismissEvent += (_, _) => answer.TrySetResult(-1);
        dialog.Show();
        focus?.RequestFocus();
        return answer.Task;
    }

    // Returns the index of the pressed button, or -1 when the window was closed with Back.
    public static Task<int> Choose(Context context, Bitmap? backdrop, string title, string message, params string[] options)
    {
        var answer = new TaskCompletionSource<int>();
        var metrics = context.Resources!.DisplayMetrics!;
        int screenWidth = metrics.WidthPixels, screenHeight = metrics.HeightPixels;
        int Size(float part) => Math.Max(8, (int)(screenWidth * part) / 8 * 8);

        var dialog = new GamepadDialog(context, Android.Resource.Style.ThemeTranslucentNoTitleBarFullScreen);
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
        // A long message scrolls with Up and Down when the text has focus.
        var scroll = new ScrollView(context) { VerticalScrollBarEnabled = true, ScrollbarFadingEnabled = false };
        scroll.AddView(text, new FrameLayout.LayoutParams(-1, -2));
        content.AddView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));

        var buttons = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        content.AddView(buttons, new LinearLayout.LayoutParams(-1, (int)(screenWidth * .05f)));
        FrameLayout AddButton(string label, int result)
        {
            var button = new FrameLayout(context) { Focusable = true, Clickable = true, ContentDescription = label };
            var surface = new PixelMenuButton.ButtonSurface(context, null, 0, 0, 1, 1);
            button.AddView(surface, new FrameLayout.LayoutParams(-1, -1));
            button.AddView(new PixelTextView(context, label, Color.Rgb(255, 250, 235), Size(options.Length > 2 ? .019f : .025f)) { Gravity = GravityFlags.Center },
                new FrameLayout.LayoutParams(-1, -1));
            button.FocusChange += (_, e) => surface.SetFocused(e.HasFocus);
            button.Click += (_, _) => { answer.TrySetResult(result); dialog.Dismiss(); };
            var layout = new LinearLayout.LayoutParams(0, -1, 1);
            if (buttons.ChildCount > 0) layout.LeftMargin = (int)(screenWidth * .015f);
            buttons.AddView(button, layout);
            return button;
        }
        var first = AddButton(options[0], 0);
        for (var i = 1; i < options.Length; i++) AddButton(options[i], i);

        dialog.SetContentView(root);
        dialog.DismissEvent += (_, _) => answer.TrySetResult(-1);
        dialog.Show();
        first.RequestFocus();
        return answer.Task;
    }
}
