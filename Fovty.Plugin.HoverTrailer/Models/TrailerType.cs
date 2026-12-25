namespace Fovty.Plugin.HoverTrailer.Models;

/// <summary>
/// Where a trailer comes from.
/// </summary>
public enum TrailerType
{
    /// <summary>
    /// A trailer file on the server.
    /// </summary>
    Local,

    /// <summary>
    /// A trailer URL from the item's metadata.
    /// </summary>
    Remote,

    /// <summary>
    /// The item's theme video, used when it has no trailer.
    /// </summary>
    ThemeVideo
}
