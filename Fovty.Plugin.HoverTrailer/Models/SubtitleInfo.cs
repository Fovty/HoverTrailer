namespace Fovty.Plugin.HoverTrailer.Models;

/// <summary>
/// The subtitles of a trailer that fit the user best.
/// </summary>
/// <param name="Index">The stream index in Jellyfin.</param>
/// <param name="Language">The language code, if known.</param>
/// <param name="Name">The display name.</param>
/// <param name="Enabled">Whether Jellyfin's own player would turn subtitles on for this user.</param>
public record SubtitleInfo(int Index, string? Language, string? Name, bool Enabled);
