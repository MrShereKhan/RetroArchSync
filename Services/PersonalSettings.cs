using System.Text;
using System.Text.RegularExpressions;

namespace RetroArchSync;

// Settings that belong to the person and the TV, not to a config. A new config takes them from the installed one.
static class PersonalSettings
{
    public const string Description = "Ачівки, нік, паролі, мова, гучність і порядок геймпадів лишаться вашими.";

    static readonly Regex Personal = new(
        @"^(cheevos_\w+|netplay_(nickname|password|spectate_password)|user_language|audio_volume"
        + @"|input_player\d+_(joypad_index|reserved_device|device_reservation_type)"
        + @"|cloud_sync_\w+|webdav_\w+|(twitch|youtube|facebook)_stream_key)$");
    static readonly Regex Line = new(@"^(\w+)[ \t]*=[^\r\n]*", RegexOptions.Multiline);

    public static byte[] Keep(byte[] incoming, byte[] installed)
    {
        // Latin1 keeps every byte, so names in any language survive.
        var own = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match line in Line.Matches(Encoding.Latin1.GetString(installed)))
            if (Personal.IsMatch(line.Groups[1].Value)) own[line.Groups[1].Value] = line.Value;

        var text = Encoding.Latin1.GetString(incoming);
        var result = Line.Replace(text, line => own.Remove(line.Groups[1].Value, out var kept) ? kept : line.Value);
        // Values the new config does not have at all go to its end.
        if (own.Count > 0)
        {
            if (result.Length > 0 && !result.EndsWith('\n')) result += "\n";
            result += string.Concat(own.Values.Select(v => v + "\n"));
        }
        return Encoding.Latin1.GetBytes(result);
    }
}
