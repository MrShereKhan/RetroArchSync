using Android.App;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace RetroArchSync;

[Activity(Label = "RetroArch Sync", MainLauncher = true, Exported = true)]
[IntentFilter(new[] { Intent.ActionMain }, Categories = new[] { "android.intent.category.LEANBACK_LAUNCHER" })]
public class MainActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        ActionBar?.Hide();
        var title = new TextView(this) { Text = "RetroArch Sync", TextSize = 28 };
        title.Gravity = GravityFlags.Center;
        SetContentView(title);
    }
}
