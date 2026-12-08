using Dalamud.Game.Config;
using Lumina.Excel.Sheets;

namespace SayMyName;

/// <summary>
/// The colour theme set in the game's options. Chat draws UIColor colours in it, so the settings window's
/// swatches and the tab colour use it too.
/// </summary>
public static class GameTheme
{
    /// <summary>The current theme: 0 Dark, 1 Light, 2 Classic FF, 3 Clear Blue; Dark if unreadable.</summary>
    public static uint Current() =>
        Plugin.GameConfig.TryGet(SystemConfigOption.ColorThemeType, out uint theme) && theme < 4 ? theme : 0;

    /// <summary>The row's colour in <paramref name="theme"/>, as 0xRRGGBBAA.</summary>
    public static uint Color(UIColor row, uint theme) => theme switch
    {
        1 => row.Light,
        2 => row.ClassicFF,
        3 => row.ClearBlue,
        _ => row.Dark,
    };
}
