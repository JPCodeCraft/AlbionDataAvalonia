using Avalonia.Platform;
using Serilog;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace AlbionDataAvalonia.Hotkeys;

/// <summary>The short sound that tells the player the hotkey worked, since nothing may show over the game.</summary>
internal static class SessionEndedSound
{
    private const uint Async = 1, NoDefault = 2, FromFile = 0x20000;

    public static void Play()
    {
        try
        {
            var file = Path.Combine(AppData.LocalPath, "cache", "session-ended.wav");
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var sound = AssetLoader.Open(new Uri("avares://AlbionDataAvalonia/Assets/session-ended.wav"));
                using var copy = File.Create(file);
                sound.CopyTo(copy);
            }

            if (OperatingSystem.IsWindows()) PlaySound(file, 0, FromFile | Async | NoDefault);
            else if (OperatingSystem.IsMacOS()) TryStart("afplay", file);
            else if (!TryStart("pw-play", file) && !TryStart("paplay", file)) TryStart("aplay", file);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not play the session sound.");
        }
    }

    private static bool TryStart(string player, string file)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(player, [file]) { UseShellExecute = false });
            return process is not null;
        }
        catch (Win32Exception)
        {
            return false; // Not installed.
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "PlaySoundW")]
    private static extern bool PlaySound(string file, nint module, uint flags);
}
