using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Fovty.Plugin.HoverTrailer.Configuration;
using Fovty.Plugin.HoverTrailer.Models;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;
using TrailerType = Fovty.Plugin.HoverTrailer.Models.TrailerType;

namespace Fovty.Plugin.HoverTrailer.Services;

/// <summary>
/// Finds the trailers of a library item.
/// </summary>
/// <remarks>
/// Order: the item's local files, its remote trailers, then the same for the series of a season (if
/// enabled). The theme video is used only when there is no trailer at all.
/// </remarks>
public partial class TrailerFinder
{
    private readonly PluginConfiguration _config;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly User? _user;
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerFinder"/> class.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    /// <param name="user">The user whose subtitle settings apply, if known.</param>
    /// <param name="logger">The logger.</param>
    public TrailerFinder(PluginConfiguration config, IMediaSourceManager mediaSourceManager, User? user, ILogger logger)
    {
        _config = config;
        _mediaSourceManager = mediaSourceManager;
        _user = user;
        _logger = logger;
    }

    /// <summary>
    /// Finds everything that can be played as a trailer of the item, best match first.
    /// </summary>
    /// <param name="item">The library item.</param>
    /// <returns>The trailers, or an empty list.</returns>
    public IReadOnlyList<TrailerInfo> Find(BaseItem item)
    {
        var sources = new List<BaseItem> { item };
        if (_config.EnableSeasonSeriesFallback && item is Season { Series: { } series })
        {
            sources.Add(series);
        }

        var trailers = sources
            .SelectMany(source => GetLocalTrailers(source).Concat(GetRemoteTrailers(source)))
            .DistinctBy(trailer => (trailer.Id, trailer.Path))
            .ToList();
        if (trailers.Count == 0 && _config.EnableThemeVideoFallback)
        {
            trailers.AddRange(sources
                .SelectMany(source => source.GetThemeVideos())
                .Take(1)
                .Select(video => CreateLocal(video, TrailerType.ThemeVideo)));
        }

        foreach (var trailer in trailers)
        {
            trailer.Title = GetTitle(item);
        }

        Debug("{ItemType} {ItemName} ({ItemId}): {Trailers}", item.GetType().Name, item.Name, item.Id, trailers.Count == 0 ? "no trailer" : string.Join(", ", trailers.Select(t => $"{t.TrailerType} {t.Name}")));
        if (trailers.Count == 0)
        {
            LogUnregisteredFiles(item);
        }

        return trailers;
    }

    // "Season 2" alone does not say of what (#30).
    private static string GetTitle(BaseItem item) =>
        item is Season { SeriesName: { Length: > 0 } seriesName } && !item.Name.StartsWith(seriesName, StringComparison.OrdinalIgnoreCase)
            ? $"{seriesName} \u2013 {item.Name}"
            : item.Name;

    // LocalTrailers is Jellyfin's own selection. Types without it, like Season, keep their trailers as plain extras.
    private IEnumerable<TrailerInfo> GetLocalTrailers(BaseItem item) =>
        (item is IHasTrailers hasTrailers ? hasTrailers.LocalTrailers : item.GetExtras([ExtraType.Trailer]))
            .Select(trailer => CreateLocal(trailer, TrailerType.Local));

    // Jellyfin's own trailer button plays the last entry, so that one comes first.
    private static IEnumerable<TrailerInfo> GetRemoteTrailers(BaseItem item) =>
        (item.RemoteTrailers ?? [])
            .Reverse()
            .Where(trailer => PlayableUrlRegex().IsMatch(trailer.Url ?? string.Empty))
            .Select(trailer => new TrailerInfo
            {
                Id = item.Id,
                Name = trailer.Name ?? item.Name,
                Path = trailer.Url,
                TrailerType = TrailerType.Remote,
                IsRemote = true
            });

    // YouTube videos and plain video files. Pages of other sites cannot be played in a preview.
    [GeneratedRegex(@"^https?://((www\.|m\.)?youtube(-nocookie)?\.com/|youtu\.be/|[^?#]+\.(mp4|m4v|webm)([?#]|$))", RegexOptions.IgnoreCase)]
    private static partial Regex PlayableUrlRegex();

    private TrailerInfo CreateLocal(BaseItem video, TrailerType type)
    {
        var info = new TrailerInfo
        {
            Id = video.Id,
            Name = video.Name,
            TrailerType = type,
            RunTimeTicks = video.RunTimeTicks
        };

        // The client needs the codecs to decide whether the browser can play the file as it is (#25).
        // Without them it uses the server's remux, which always works.
        try
        {
            var streams = video.GetMediaStreams();
            var picture = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
            var sound = streams.Where(s => s.Type == MediaStreamType.Audio).OrderByDescending(s => s.IsDefault).FirstOrDefault();
            info.Container = Path.GetExtension(video.Path)?.TrimStart('.').ToLowerInvariant();
            info.VideoCodec = picture?.Codec?.ToLowerInvariant();
            info.VideoBitDepth = picture?.BitDepth;
            info.AudioCodec = sound?.Codec?.ToLowerInvariant();
            info.Subtitle = GetSubtitle(video, streams);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the media streams of trailer {TrailerName}", video.Name);
        }

        return info;
    }

    // Jellyfin picks the subtitles that fit the user's settings, as for its own player. Without a pick
    // the first ones are still offered. Picture formats like PGS cannot be shown in a preview.
    private SubtitleInfo? GetSubtitle(BaseItem video, IReadOnlyList<MediaStream> streams)
    {
        var texts = streams.Where(s => s.Type == MediaStreamType.Subtitle && s.IsTextSubtitleStream).ToList();
        if (!_config.EnableSubtitles || texts.Count == 0)
        {
            return null;
        }

        var pick = _user is null
            ? null
            : _mediaSourceManager.GetStaticMediaSources(video, false, _user).FirstOrDefault()?.DefaultSubtitleStreamIndex;
        var picked = streams.FirstOrDefault(s => s.Type == MediaStreamType.Subtitle && s.Index == pick);
        var language = picked?.Language ?? _user?.SubtitleLanguagePreference;
        var subtitle = texts.Find(s => s.Index == pick)
            ?? texts.OrderByDescending(s => string.Equals(s.Language, language, StringComparison.OrdinalIgnoreCase)).ThenBy(s => s.IsForced).First();

        // If the pick is a picture format, only text in the same language can stand in for it.
        var enabled = picked is not null && string.Equals(subtitle.Language, picked.Language, StringComparison.OrdinalIgnoreCase);
        return new SubtitleInfo(subtitle.Index, subtitle.Language, subtitle.DisplayTitle, enabled);
    }

    // Helps with "my trailer file is not found": lists files that look like trailers but that Jellyfin did not register.
    private void LogUnregisteredFiles(BaseItem item)
    {
        if (!_config.EnableDebugLogging || string.IsNullOrEmpty(item.Path))
        {
            return;
        }

        try
        {
            var files = Directory.EnumerateFiles(item.ContainingFolderPath)
                .Select(Path.GetFileName)
                .Where(name => name!.Contains("trailer", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (files.Count > 0)
            {
                Debug("Files in {Folder} that look like trailers but are not registered in Jellyfin: {Files}", item.ContainingFolderPath, string.Join(", ", files));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug("Could not list the folder of {ItemName}: {Message}", item.Name, ex.Message);
        }
    }

    // Jellyfin's log hides the Debug level unless logging.json is changed, so the plugin's debug mode logs as Information.
    private void Debug(string message, params object?[] args)
    {
        if (_config.EnableDebugLogging)
        {
            _logger.LogInformation(message, args);
        }
    }
}
