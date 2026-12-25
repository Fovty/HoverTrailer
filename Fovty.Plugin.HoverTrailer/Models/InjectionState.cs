namespace Fovty.Plugin.HoverTrailer.Models;

/// <summary>
/// How the client script gets into the web client.
/// </summary>
public enum InjectionState
{
    /// <summary>
    /// Turned off in the settings.
    /// </summary>
    Disabled,

    /// <summary>
    /// Added by the File Transformation plugin when the page is served.
    /// </summary>
    FileTransformation,

    /// <summary>
    /// Written into Jellyfin's index.html.
    /// </summary>
    IndexFile,

    /// <summary>
    /// The index.html could not be changed.
    /// </summary>
    Failed
}
