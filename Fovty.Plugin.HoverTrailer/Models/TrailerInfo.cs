using System;
using System.Collections.Generic;

namespace Fovty.Plugin.HoverTrailer.Models;

/// <summary>
/// A trailer and what the web client needs to play it.
/// </summary>
public class TrailerInfo
{
    /// <summary>
    /// Gets or sets the id of the video item, or for remote trailers the id of the item they belong to.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the title of the movie, series or season the trailer was requested for.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// Gets or sets the name of the trailer.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the URL of a remote trailer. Null for files on the server, which are streamed by id.
    /// </summary>
    public string? Path { get; set; }

    /// <summary>
    /// Gets or sets the kind of trailer.
    /// </summary>
    public TrailerType TrailerType { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <see cref="Path"/> points to another site.
    /// </summary>
    public bool IsRemote { get; set; }

    /// <summary>
    /// Gets or sets the length in ticks, if known.
    /// </summary>
    public long? RunTimeTicks { get; set; }

    /// <summary>
    /// Gets or sets the file extension without the dot, for example "mp4". Null for remote trailers.
    /// </summary>
    public string? Container { get; set; }

    /// <summary>
    /// Gets or sets the video codec as reported by Jellyfin, for example "h264".
    /// </summary>
    public string? VideoCodec { get; set; }

    /// <summary>
    /// Gets or sets the bit depth of the video.
    /// </summary>
    public int? VideoBitDepth { get; set; }

    /// <summary>
    /// Gets or sets the codec of the audio track that plays by default, for example "aac".
    /// </summary>
    public string? AudioCodec { get; set; }

    /// <summary>
    /// Gets or sets the subtitles. Null if there are none in text form, and for remote trailers.
    /// </summary>
    public SubtitleInfo? Subtitle { get; set; }

    /// <summary>
    /// Gets or sets the item's other trailers, best match first.
    /// </summary>
    public IReadOnlyList<TrailerInfo>? Alternatives { get; set; }
}
