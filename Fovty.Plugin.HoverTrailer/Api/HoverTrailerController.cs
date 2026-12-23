using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net.Mime;
using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Fovty.Plugin.HoverTrailer.Exceptions;
using Fovty.Plugin.HoverTrailer.Helpers;
using Fovty.Plugin.HoverTrailer.Models;

namespace Fovty.Plugin.HoverTrailer.Api;

/// <summary>
/// The hover trailer controller.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("HoverTrailer")]
[Produces(MediaTypeNames.Application.Json)]
public class HoverTrailerController : ControllerBase
{
    private readonly ILogger<HoverTrailerController> _logger;
    private readonly ILibraryManager _libraryManager;
    private readonly IServerConfigurationManager _serverConfigurationManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="HoverTrailerController"/> class.
    /// </summary>
    /// <param name="logger">Instance of the <see cref="ILogger{HoverTrailerController}"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="serverConfigurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    public HoverTrailerController(ILogger<HoverTrailerController> logger, ILibraryManager libraryManager, IServerConfigurationManager serverConfigurationManager)
    {
        _logger = logger;
        _libraryManager = libraryManager;
        _serverConfigurationManager = serverConfigurationManager;
    }

    /// <summary>
    /// Gets the client-side script for hover trailer functionality.
    /// </summary>
    /// <returns>The client script.</returns>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public ActionResult GetClientScript()
    {
        var requestId = GenerateRequestId();

        try
        {
            var config = Plugin.Instance?.Configuration;
            if (config == null)
            {
                LoggingHelper.LogError(_logger, "Plugin configuration is null");
                var error = new ErrorResponse("CONFIG_ERROR", "Plugin configuration not available")
                {
                    RequestId = requestId
                };
                return StatusCode(500, error);
            }

            if (!config.EnableHoverPreview)
            {
                LoggingHelper.LogDebug(_logger, "Hover preview is disabled in configuration");
                var error = new ErrorResponse("FEATURE_DISABLED", "Hover preview is disabled")
                {
                    RequestId = requestId
                };
                return NotFound(error);
            }

            // Validate configuration before serving script
            var validationErrors = config.GetValidationErrors().ToList();
            if (validationErrors.Any())
            {
                LoggingHelper.LogWarning(_logger, "Configuration validation failed: {Errors}", string.Join("; ", validationErrors));
                var error = ErrorResponse.FromConfigurationErrors(validationErrors, requestId);
                return BadRequest(error);
            }

            var basePath = GetBasePath();
            var script = GetHoverTrailerScript(config, basePath);
            LoggingHelper.LogDebug(_logger, "Successfully served client script with base path: {BasePath}", basePath);
            return Content(script, "application/javascript");
        }
        catch (ConfigurationException ex)
        {
            LoggingHelper.LogError(_logger, ex, "Configuration error serving client script");
            var error = ErrorResponse.FromException(ex, requestId);
            return BadRequest(error);
        }
        catch (Exception ex)
        {
            LoggingHelper.LogError(_logger, ex, "Unexpected error serving client script");
            var error = ErrorResponse.FromException(ex, requestId);
            return StatusCode(500, error);
        }
    }

    /// <summary>
    /// Gets trailer information for a specific item (Movie, Series or Season).
    /// </summary>
    /// <remarks>
    /// Lookup order: local trailer, remote trailer, theme video. A season without a trailer of its
    /// own falls back to its series when <c>EnableSeasonSeriesFallback</c> is on (issue #28); any
    /// trailer, including the series', wins over a theme video.
    /// </remarks>
    /// <param name="itemId">The item ID.</param>
    /// <returns>The trailer information.</returns>
    [HttpGet("TrailerInfo/{itemId}")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public ActionResult<TrailerInfo> GetTrailerInfo([FromRoute] Guid itemId)
    {
        var requestId = GenerateRequestId();

        try
        {
            if (itemId == Guid.Empty)
            {
                LoggingHelper.LogWarning(_logger, "Invalid item ID provided: {ItemId}", itemId);
                var invalidError = new ErrorResponse("INVALID_ARGUMENT", "Item ID cannot be empty")
                {
                    RequestId = requestId
                };
                return BadRequest(invalidError);
            }

            var item = _libraryManager.GetItemById(itemId);
            if (item == null)
            {
                LoggingHelper.LogDebug(_logger, "Item not found with ID: {ItemId}", itemId);
                var notFoundError = new ErrorResponse("ITEM_NOT_FOUND", "Item not found", $"No item found with ID: {itemId}")
                {
                    RequestId = requestId
                };
                return NotFound(notFoundError);
            }

            LoggingHelper.LogDebug(_logger, "Looking up trailer for {ItemType} {ItemName} (ID: {ItemId}, path: {ItemPath})",
                item.GetType().Name, item.Name, itemId, item.Path ?? "null");

            var pluginConfig = Plugin.Instance?.Configuration;

            // Items whose trailers count for the hovered card, best match first.
            var sources = new List<BaseItem> { item };
            if (item is Season season && pluginConfig?.EnableSeasonSeriesFallback == true)
            {
                var series = season.Series;
                if (series != null)
                {
                    sources.Add(series);
                }
            }

            var trailerInfo = sources.Select(FindTrailer).FirstOrDefault(t => t != null);
            if (trailerInfo == null && pluginConfig?.EnableThemeVideoFallback == true)
            {
                trailerInfo = sources.Select(FindThemeVideo).FirstOrDefault(t => t != null);
            }

            if (trailerInfo != null)
            {
                return Ok(trailerInfo);
            }

            LoggingHelper.LogDebug(_logger, "No trailer found for item: {ItemName} (ID: {ItemId})", item.Name, itemId);
            LogUndetectedTrailerFiles(item);

            var error = new ErrorResponse("TRAILER_NOT_FOUND", "No trailer found for this item",
                $"Item '{item.Name}' does not have any local or remote trailers available")
            {
                RequestId = requestId
            };
            return NotFound(error);
        }
        catch (UnauthorizedAccessException ex)
        {
            LoggingHelper.LogError(_logger, ex, "Unauthorized access getting trailer info for item {ItemId}", itemId);
            var error = ErrorResponse.FromException(ex, requestId);
            return StatusCode(403, error);
        }
        catch (Exception ex)
        {
            LoggingHelper.LogError(_logger, ex, "Unexpected error getting trailer info for item {ItemId}", itemId);
            var error = ErrorResponse.FromException(ex, requestId);
            return StatusCode(500, error);
        }
    }

    /// <summary>
    /// Finds the trailer that belongs to the item itself: a local file first, then a remote URL.
    /// </summary>
    /// <param name="item">The item to search.</param>
    /// <returns>The trailer information, or <c>null</c> if the item has no trailer.</returns>
    private TrailerInfo? FindTrailer(BaseItem item)
    {
        // LocalTrailers matches Jellyfin's native selection; types without it (Season) keep their
        // trailers as plain extras.
        var localTrailers = (item is IHasTrailers hasTrailers
            ? hasTrailers.LocalTrailers
            : item.GetExtras(new[] { ExtraType.Trailer })).ToList();

        LoggingHelper.LogDebug(_logger, "{ItemName}: {LocalCount} local and {RemoteCount} remote trailers",
            item.Name, localTrailers.Count, item.RemoteTrailers?.Count ?? 0);

        var localTrailer = localTrailers.FirstOrDefault();
        if (localTrailer != null)
        {
            LoggingHelper.LogDebug(_logger, "Using local trailer {TrailerName} (ID: {TrailerId}, path: {TrailerPath})",
                localTrailer.Name, localTrailer.Id, localTrailer.Path);
            return CreateLocalInfo(localTrailer, localTrailer.Name, TrailerType.Local, "Local File");
        }

        var remoteTrailer = item.RemoteTrailers?.LastOrDefault();
        if (remoteTrailer != null)
        {
            LoggingHelper.LogDebug(_logger, "Using remote trailer {TrailerUrl}", remoteTrailer.Url);
            return new TrailerInfo
            {
                Id = item.Id, // Remote trailers don't have their own ID
                Name = remoteTrailer.Name ?? $"{item.Name} - Trailer",
                Path = remoteTrailer.Url,
                RunTimeTicks = null, // Remote trailers typically don't have runtime info
                HasSubtitles = false, // Remote trailers typically don't have subtitle info
                TrailerType = TrailerType.Remote,
                IsRemote = true,
                Source = GetTrailerSource(remoteTrailer.Url)
            };
        }

        return null;
    }

    /// <summary>
    /// Finds the item's own theme video.
    /// </summary>
    /// <param name="item">The item to search.</param>
    /// <returns>The theme video as trailer information, or <c>null</c> if there is none.</returns>
    private TrailerInfo? FindThemeVideo(BaseItem item)
    {
        var themeVideo = item.GetThemeVideos().FirstOrDefault();
        if (themeVideo == null)
        {
            return null;
        }

        LoggingHelper.LogDebug(_logger, "Using theme video of {ItemName} (ID: {ThemeVideoId})", item.Name, themeVideo.Id);
        return CreateLocalInfo(themeVideo, themeVideo.Name ?? $"{item.Name} - Theme", TrailerType.ThemeVideo, "Theme Video");
    }

    /// <summary>
    /// Builds the trailer information for a video file on the server.
    /// </summary>
    /// <param name="media">The trailer or theme video item.</param>
    /// <param name="name">The display name.</param>
    /// <param name="type">The trailer type.</param>
    /// <param name="source">The user-friendly source name.</param>
    /// <returns>The trailer information.</returns>
    private TrailerInfo CreateLocalInfo(BaseItem media, string name, TrailerType type, string source)
    {
        var info = new TrailerInfo
        {
            Id = media.Id,
            Name = name,
            Path = media.Path,
            RunTimeTicks = media.RunTimeTicks,
            HasSubtitles = false, // Default value since BaseItem doesn't have HasSubtitles
            TrailerType = type,
            IsRemote = false,
            Source = source
        };
        ApplyMediaInfo(info, media);
        return info;
    }

    /// <summary>
    /// Debugging aid: logs files in the item's folder that look like trailers although Jellyfin did
    /// not register them. Does nothing unless debug logging is on, and never fails the request.
    /// </summary>
    /// <param name="item">The item without a trailer.</param>
    private void LogUndetectedTrailerFiles(BaseItem item)
    {
        if (Plugin.Instance?.Configuration.EnableDebugLogging != true || string.IsNullOrEmpty(item.Path))
        {
            return;
        }

        try
        {
            var folder = item.ContainingFolderPath;
            if (string.IsNullOrEmpty(folder) || !System.IO.Directory.Exists(folder))
            {
                return;
            }

            var candidates = System.IO.Directory.EnumerateFiles(folder)
                .Select(f => System.IO.Path.GetFileName(f))
                .Where(f => f.Contains("trailer", StringComparison.OrdinalIgnoreCase))
                .ToList();
            LoggingHelper.LogDebug(_logger, "Files named like a trailer in {Folder} that Jellyfin did not register: {Files}",
                folder, candidates.Count > 0 ? string.Join(", ", candidates) : "none");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            LoggingHelper.LogDebug(_logger, "Could not list the folder of {ItemName}: {Message}", item.Name, ex.Message);
        }
    }

    /// <summary>
    /// Gets all movies that have trailers available for hover preview.
    /// </summary>
    /// <returns>List of movies with trailers.</returns>
    [HttpGet("MoviesWithTrailers")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public ActionResult<IEnumerable<MovieTrailerInfo>> GetMoviesWithTrailers()
    {
        var requestId = GenerateRequestId();

        try
        {
            LoggingHelper.LogDebug(_logger, "Retrieving all movies with trailers");

            var movies = _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = new[] { Jellyfin.Data.Enums.BaseItemKind.Movie },
                IsVirtualItem = false,
                Recursive = true
            }).OfType<Movie>().ToList();

            var moviesWithTrailers = movies
                .Select(m =>
                {
                    var movieTrailers = m.GetExtras(new[] { ExtraType.Trailer });
                    return new { Movie = m, Trailers = movieTrailers };
                })
                .Where(x => x.Trailers.Any())
                .Select(x => new MovieTrailerInfo
                {
                    Id = x.Movie.Id,
                    Name = x.Movie.Name,
                    HasTrailer = true,
                    TrailerCount = x.Trailers.Count()
                })
                .ToList();

            LoggingHelper.LogDebug(_logger, "Successfully retrieved {Count} movies with trailers", moviesWithTrailers.Count);
            return Ok(moviesWithTrailers);
        }
        catch (UnauthorizedAccessException ex)
        {
            LoggingHelper.LogError(_logger, ex, "Unauthorized access getting movies with trailers");
            var error = ErrorResponse.FromException(ex, requestId);
            return StatusCode(403, error);
        }
        catch (Exception ex)
        {
            LoggingHelper.LogError(_logger, ex, "Unexpected error getting movies with trailers");
            var error = ErrorResponse.FromException(ex, requestId);
            return StatusCode(500, error);
        }
    }

    /// <summary>
    /// Gets the configuration status for the plugin.
    /// </summary>
    /// <returns>The configuration status.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public ActionResult<HoverTrailerStatus> GetStatus()
    {
        var requestId = GenerateRequestId();

        try
        {
            LoggingHelper.LogDebug(_logger, "Retrieving plugin status");

            var config = Plugin.Instance?.Configuration;
            var status = new HoverTrailerStatus
            {
                IsEnabled = config?.EnableHoverPreview ?? false,
                HoverDelayMs = config?.HoverDelayMs ?? 1000
            };

            LoggingHelper.LogDebug(_logger, "Successfully retrieved plugin status");
            return Ok(status);
        }
        catch (Exception ex)
        {
            LoggingHelper.LogError(_logger, ex, "Unexpected error getting plugin status");
            var error = ErrorResponse.FromException(ex, requestId);
            return StatusCode(500, error);
        }
    }

    /// <summary>
    /// Fills the container/codec fields of a local trailer so the client can decide whether the
    /// browser can play the file as-is (seekable <c>?static=true</c> stream) or needs the server
    /// remux (issue #25). Any failure leaves the fields null, which the client treats as "remux".
    /// </summary>
    /// <param name="info">The trailer info to fill.</param>
    /// <param name="media">The local trailer or theme video item.</param>
    private void ApplyMediaInfo(TrailerInfo info, BaseItem media)
    {
        try
        {
            var extension = System.IO.Path.GetExtension(media.Path);
            info.Container = string.IsNullOrEmpty(extension) ? null : extension.TrimStart('.').ToLowerInvariant();

            var streams = media.GetMediaStreams();
            var video = streams.FirstOrDefault(s => s.Type == MediaStreamType.Video);
            // Browsers play the container's default audio track; mirror that choice.
            var audio = streams.FirstOrDefault(s => s.Type == MediaStreamType.Audio && s.IsDefault)
                ?? streams.FirstOrDefault(s => s.Type == MediaStreamType.Audio);

            info.VideoCodec = video?.Codec?.ToLowerInvariant();
            info.VideoBitDepth = video?.BitDepth;
            info.AudioCodec = audio?.Codec?.ToLowerInvariant();

            LoggingHelper.LogDebug(_logger, "Local trailer media info: container={Container}, video={VideoCodec} ({BitDepth}-bit), audio={AudioCodec}",
                info.Container ?? "?", info.VideoCodec ?? "?", info.VideoBitDepth?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?", info.AudioCodec ?? "?");
        }
        catch (Exception ex)
        {
            LoggingHelper.LogWarning(_logger, "Could not read media streams for trailer {TrailerId}; client will use the remux stream: {Message}", media.Id, ex.Message);
        }
    }

    /// <summary>
    /// Retrieves the base path from Jellyfin's network configuration.
    /// </summary>
    /// <returns>The configured base path or empty string if unavailable.</returns>
    private string GetBasePath()
    {
        try
        {
            LoggingHelper.LogDebug(_logger, "Retrieving base path from network configuration...");

            var networkConfig = _serverConfigurationManager.GetConfiguration("network");
            var configType = networkConfig.GetType();
            var basePathField = configType.GetProperty("BaseUrl");
            var confBasePath = basePathField?.GetValue(networkConfig)?.ToString()?.Trim('/');

            var basePath = string.IsNullOrEmpty(confBasePath) ? "" : "/" + confBasePath;

            LoggingHelper.LogDebug(_logger, "Retrieved base path: '{BasePath}'", basePath);
            return basePath;
        }
        catch (Exception ex)
        {
            LoggingHelper.LogWarning(_logger, "Unable to get base path from network configuration, using default '': {Message}", ex.Message);
            LoggingHelper.LogDebug(_logger, "Base path retrieval error details: {Exception}", ex.ToString());
            return "";
        }
    }

    /// <summary>
    /// Gets the hover trailer client script.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="basePath">The base path for API URLs.</param>
    /// <returns>The client script.</returns>
    private static string GetHoverTrailerScript(Configuration.PluginConfiguration config, string basePath)
    {
        return $@"
(function() {{
    'use strict';

    const BASE_PATH = '{basePath}';
    const API_BASE_URL = window.location.origin + BASE_PATH;
    const HOVER_DELAY = {config.HoverDelayMs};
    const DEBUG_LOGGING = {config.EnableDebugLogging.ToString().ToLower()};
    const PREVIEW_POSITIONING_MODE = '{config.PreviewPositioningMode}';
    const PREVIEW_FIXED_POSITION = '{config.PreviewFixedPosition}';
    const PREVIEW_FIXED_MARGIN_PCT = {config.PreviewFixedMarginPercent};
    const PREVIEW_OFFSET_X = {config.PreviewOffsetX};
    const PREVIEW_OFFSET_Y = {config.PreviewOffsetY};
    const PREVIEW_WIDTH = {config.PreviewWidth};
    const PREVIEW_HEIGHT = {config.PreviewHeight};
    const PREVIEW_OPACITY = {config.PreviewOpacity.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)};
    const PREVIEW_BORDER_RADIUS = {config.PreviewBorderRadius};
    const PREVIEW_SIZING_MODE = '{config.PreviewSizingMode}';
    const PREVIEW_SIZE_PERCENTAGE = {config.PreviewSizePercentage};
    const ENABLE_PREVIEW_AUDIO = {config.EnablePreviewAudio.ToString().ToLower()};
    const PREVIEW_VOLUME = {config.PreviewVolume};
    const REMOTE_VIDEO_QUALITY = '{config.RemoteVideoQuality}';
    // Native iframe render dimensions tied to the requested quality. YouTube's
    // adaptive selector reads the iframe's pixel dimensions: ≥1280px wide →
    // 720p, ≥1920px → 1080p. We render at the target tier and let CSS
    // transform: scale(...) fit the container, so even tiny poster cards get
    // an HD source stream instead of YouTube serving 240/360p to undersized
    // iframes (the prior behaviour). Container CSS dimensions still match
    // FitContent / Manual sizing exactly — only the iframe element's intrinsic
    // pixel buffer changes.
    const NATIVE_IFRAME_DIMS = (() => {{
        switch (REMOTE_VIDEO_QUALITY) {{
            case 'hd2160': return {{ w: 3840, h: 2160 }};
            case 'hd1080': return {{ w: 1920, h: 1080 }};
            case 'hd720':  return {{ w: 1280, h: 720 }};
            case 'hd480':  return {{ w: 854,  h: 480 }};
            default:       return {{ w: 1920, h: 1080 }}; // 'adaptive'
        }}
    }})();
    const BACKGROUND_BLUR_MODE = '{config.GetEffectiveBackgroundBlurMode()}';
    const BACKGROUND_BLUR_FALLOFF_RADIUS = {config.BackgroundBlurFalloffRadius};
    const ENABLE_TOAST_NOTIFICATIONS = {config.EnableToastNotifications.ToString().ToLower()};
    const ENABLE_HOVER_PROGRESS_INDICATOR = {config.EnableHoverProgressIndicator.ToString().ToLower()};
    const ENABLE_PERSISTENT_PREVIEW = {config.EnablePersistentPreview.ToString().ToLower()};
    // Issue #23: when true, a playing/loading persistent preview is never
    // replaced by hovering another card — the user must dismiss it first.
    const LOCK_TRAILER_WHILE_PLAYING = {config.LockTrailerWhilePlaying.ToString().ToLower()};
    const ENABLE_FOCUS_TRIGGER = {config.EnableFocusTrigger.ToString().ToLower()};
    const ENABLE_ANCHOR_PIN_TO_VIEWPORT = {config.EnableAnchorPinToViewport.ToString().ToLower()};
    // Effective gating: trailer controls require Persistent Preview to be
    // useful (otherwise the preview vanishes on mouseleave before the user
    // can reach the controls). Compute the effective bool server-side so the
    // JS doesn't have to re-check.
    const ENABLE_TRAILER_CONTROLS = {(config.EnablePersistentPreview && config.EnableTrailerControls).ToString().ToLower()};
    const ENABLE_TRAILER_LOOP = {config.EnableTrailerLoop.ToString().ToLower()};

    // Disable on touch devices: hover UX doesn't apply and mobile WebViews
    // exhibit freezes around iframe cleanup (issue #15).
    const isTouchDevice =
        /android|iphone|ipad|ipod/i.test(navigator.userAgent) ||
        navigator.maxTouchPoints > 1 ||
        window.matchMedia('(hover: none)').matches;
    if (isTouchDevice) {{
        console.log('[HoverTrailer] Touch device detected, plugin disabled');
        return;
    }}

    let hoverTimeout;
    let currentPreview;
    let currentCardElement;
    let isPlaying = false;
    // Issue #23: true while an intended preview's TrailerInfo fetch is in
    // flight, BEFORE currentPreview is assigned (that only happens after the
    // fetch resolves). The lock checks this so a second card hovered during
    // the network window can't slip through and abort the intended fetch.
    let previewPending = false;
    let resizeHandler;
    let cardWatchTimer = null; // non-persistent mode: polls that the anchor card still exists
    let anchorTrackerRafId = null;
    let anchorScrollHandler = null; // capture-phase scroll listener for AnchorToCard
    let blurHaloScrollHandler = null; // capture-phase scroll listener — translates backdrop to follow preview
    let blurHaloAnchorLeft = 0;      // viewport coords of preview when mask was rendered
    let blurHaloAnchorTop = 0;
    let blurHaloAnchorWidth = 0;     // preview size when mask was rendered — re-render on change
    let blurHaloAnchorHeight = 0;
    let persistentDismissHandlers = null; // {{click, keydown}} when ENABLE_PERSISTENT_PREVIEW is active
    // After exiting fullscreen, the same Escape press would otherwise cascade
    // into hidePreview(). The trailer controls' fullscreenchange listener
    // sets this flag for ~250 ms to swallow that follow-up Escape.
    let suppressEscapeOnce = false;
    // Browsers fire a 'resize' event AFTER fullscreenchange has already
    // cleared document.fullscreenElement when exiting FS. Without a guard,
    // resizeHandler sees no fullscreen and tears down the preview. Set
    // this in fullscreenchange and check in resizeHandler.
    let recentFsExit = false;

    // Issue #27: a card is only a valid preview anchor while it is attached
    // AND rendered. Jellyfin keeps previous pages in the DOM but hidden
    // (display:none) after navigation, so a stale card is still isConnected
    // yet has no layout box. Anchoring to it produced an invisible 0x0
    // preview that kept playing audio behind a full-screen blur.
    function htCardVisible(card) {{
        return !!card && card.isConnected && card.getClientRects().length > 0;
    }}

    // Inflate the halo backdrop beyond the viewport so we can translate it
    // freely during scroll without exposing unblurred edges.
    const HALO_INFLATE = 1500;
    // Keep AnchorToCard previews fully on-screen when a card sits near the
    // viewport edge. Margin is a small cosmetic gap. If the preview is wider
    // or taller than the viewport (user-configured percentage too aggressive),
    // pin to the margin — never push past.
    const ANCHOR_VIEWPORT_MARGIN = 8;
    function clampAnchorToViewport(anchorX, anchorY, width, height) {{
        const vw = window.innerWidth;
        const vh = window.innerHeight;
        const maxX = Math.max(ANCHOR_VIEWPORT_MARGIN, vw - width - ANCHOR_VIEWPORT_MARGIN);
        const maxY = Math.max(ANCHOR_VIEWPORT_MARGIN, vh - height - ANCHOR_VIEWPORT_MARGIN);
        return {{
            x: Math.min(maxX, Math.max(ANCHOR_VIEWPORT_MARGIN, anchorX)),
            y: Math.min(maxY, Math.max(ANCHOR_VIEWPORT_MARGIN, anchorY)),
        }};
    }}

    // ── Fix Position Mode geometry (issue #20) ────────────────────────
    // Shared container chrome (everything except the position properties) so
    // the positioning branches can't drift. Used by the Fix Position branch
    // in both createYouTubePreview and createVideoPreview.
    function htContainerChrome(w, h) {{
        return `
            width: ${{w}}px;
            height: ${{h}}px;
            border-radius: ${{PREVIEW_BORDER_RADIUS}}px;
            /* Compositor-level clip — overflow:hidden + border-radius isn't
               enough when an iframe child has transform: scale(); clip-path
               forces strict raster clipping so the corners stay round. */
            clip-path: inset(0 round ${{PREVIEW_BORDER_RADIUS}}px);
            overflow: hidden;
            background: #000;
            box-shadow: 0 4px 12px rgba(0,0,0,0.5);
            z-index: 10000;
            pointer-events: none;
            opacity: 0;
            transition: opacity 0.3s ease;
        `;
    }}
    // Percentage-anchored fixed position: centre or one of four corners.
    // Percentages keep it resolution-independent. Corners pin to an edge with
    // a percentage margin and use NO transform, so the bottom-left rounded
    // corner still clips in Chromium (same reason AnchorToCard avoids it).
    function htFixedPositionCss() {{
        const m = PREVIEW_FIXED_MARGIN_PCT;
        switch (PREVIEW_FIXED_POSITION) {{
            case 'TopLeft':     return `top: ${{m}}%; left: ${{m}}%;`;
            case 'TopRight':    return `top: ${{m}}%; right: ${{m}}%;`;
            case 'BottomLeft':  return `bottom: ${{m}}%; left: ${{m}}%;`;
            case 'BottomRight': return `bottom: ${{m}}%; right: ${{m}}%;`;
            case 'Center':
            default:            return `top: 50%; left: 50%; transform: translate(-50%, -50%);`;
        }}
    }}
    // Saved drag-resize size (#20), as viewport fractions, clamped sane.
    function htHasSavedSize() {{
        const p = htReadPrefs();
        return typeof p.wPct === 'number' && typeof p.aspect === 'number' && p.aspect > 0;
    }}
    // Restore a saved drag-resize. Stored as width fraction + aspect (NOT a
    // height fraction) so replaying on a different-aspect viewport preserves
    // the locked aspect ratio instead of stretching. Clamped uniformly so it
    // never exceeds 95% of either axis or drops below a sane minimum width.
    function htFixedSize(baseW, baseH) {{
        const p = htReadPrefs();
        if (typeof p.wPct === 'number' && typeof p.aspect === 'number' && p.aspect > 0) {{
            const minW = 160;
            let w = p.wPct * window.innerWidth;
            let h = w / p.aspect;
            const s = Math.min(1, (window.innerWidth * 0.95) / w, (window.innerHeight * 0.95) / h);
            w *= s; h *= s;
            if (w < minW) {{ w = minW; h = w / p.aspect; }}
            return {{ w: Math.round(w), h: Math.round(h) }};
        }}
        return {{ w: baseW, h: baseH }};
    }}
    // Fix Position placement: a saved drag position (#20) wins over the preset
    // anchor, clamped to the viewport so a stale position can't strand the
    // preview off-screen on a smaller window.
    function htSavedPosition(w, h) {{
        const p = htReadPrefs();
        if (typeof p.posXPct !== 'number' || typeof p.posYPct !== 'number') return null;
        return clampAnchorToViewport(
            Math.round(p.posXPct * window.innerWidth),
            Math.round(p.posYPct * window.innerHeight),
            w, h);
    }}
    function htFixedPlacementCss(w, h) {{
        const c = htSavedPosition(w, h);
        return c ? `top: ${{c.y}}px; left: ${{c.x}}px;` : htFixedPositionCss();
    }}
    function htClearPlacement() {{
        const p = htReadPrefs();
        delete p.posXPct; delete p.posYPct; delete p.wPct; delete p.hPct; delete p.aspect;
        try {{ localStorage.setItem(HT_PREFS_KEY, JSON.stringify(p)); }} catch (e) {{}}
    }}

    // Cards that get a hover preview. Require .card class to skip Jellyfin's
    // title <a> links (textActionButton), and exclude .chapterCard so
    // scene/chapter buttons on details pages don't fire. Both data-type and
    // data-itemtype variants exist across Jellyfin versions so we accept either.
    const CARD_SELECTOR = ['Movie', 'Series', 'Season']
        .flatMap(t => ['data-type', 'data-itemtype'].map(a => `.card[${{a}}=""${{t}}""]:not(.chapterCard)`))
        .join(', ');

    let attachedCards = new WeakSet(); // Track actual card elements that already have listeners
    let mutationDebounce = null;
    let currentToast = null;
    let toastTimeout = null;
    let previewGeneration = 0;
    let currentAbortController = null;
    let htInteracting = false; // true during a Fix Position drag-move/resize (#20)

    // ── Per-device preference store (issue #20) ───────────────────────
    // Remembering a user's manual adjustment (volume/mute/size/position) is
    // per-device state, so it lives in localStorage — NOT the global, admin-only plugin
    // config. A normal viewer can't write plugin config (it's admin-gated),
    // and writing it would clobber the shared default for everyone. The
    // injected C# config values stay the first-run seed; once the user
    // adjusts something it overrides the seed on this device only. Every
    // access is try/catch-guarded so disabled or full storage (private mode,
    // quota) degrades to in-session-only and never breaks the preview.
    const HT_PREFS_KEY = 'hovertrailer.prefs.v1';
    function htReadPrefs() {{
        try {{
            const raw = localStorage.getItem(HT_PREFS_KEY);
            if (!raw) return {{}};
            const obj = JSON.parse(raw);
            return (obj && typeof obj === 'object') ? obj : {{}};
        }} catch (e) {{
            return {{}};
        }}
    }}
    function htWritePrefs(patch) {{
        try {{
            const merged = Object.assign(htReadPrefs(), patch);
            localStorage.setItem(HT_PREFS_KEY, JSON.stringify(merged));
        }} catch (e) {{
            /* storage unavailable — adjustments stay in-session only */
        }}
    }}
    // Saved volume (0-100) layered over the PREVIEW_VOLUME seed, validated.
    function htEffectiveVolume() {{
        const p = htReadPrefs();
        const n = (typeof p.volume === 'number') ? p.volume : parseInt(p.volume, 10);
        return (Number.isFinite(n) && n >= 0 && n <= 100) ? n : PREVIEW_VOLUME;
    }}
    // Saved mute flag; defaults to muted only when audio is disabled.
    function htEffectiveMuted() {{
        const p = htReadPrefs();
        return (typeof p.muted === 'boolean') ? p.muted : !ENABLE_PREVIEW_AUDIO;
    }}

    function log(message, ...args) {{
        if (DEBUG_LOGGING) {{
            console.log('[HoverTrailer]', message, ...args);
        }}
    }}

    // Toast notification styles
    const toastStyles = document.createElement('style');
    toastStyles.textContent = `
        .hovertrailer-toast {{
            position: fixed;
            bottom: 24px;
            right: 24px;
            padding: 12px 20px;
            border-radius: 8px;
            font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Oxygen, Ubuntu, sans-serif;
            font-size: 14px;
            font-weight: 500;
            color: #fff;
            z-index: 10001;
            opacity: 0;
            transform: translateY(10px);
            transition: opacity 0.3s ease, transform 0.3s ease;
            pointer-events: none;
            display: flex;
            align-items: center;
            gap: 10px;
            box-shadow: 0 4px 12px rgba(0, 0, 0, 0.4);
            backdrop-filter: blur(10px);
            -webkit-backdrop-filter: blur(10px);
        }}
        .hovertrailer-toast.visible {{
            opacity: 1;
            transform: translateY(0);
        }}
        .hovertrailer-toast.loading {{
            background: rgba(0, 120, 212, 0.9);
        }}
        .hovertrailer-toast.error {{
            background: rgba(200, 120, 40, 0.9);
        }}
        .hovertrailer-toast.success {{
            background: rgba(40, 167, 69, 0.9);
        }}
        .hovertrailer-toast-spinner {{
            width: 16px;
            height: 16px;
            border: 2px solid rgba(255, 255, 255, 0.3);
            border-top-color: #fff;
            border-radius: 50%;
            animation: hovertrailer-spin 0.8s linear infinite;
        }}
        @keyframes hovertrailer-spin {{
            to {{ transform: rotate(360deg); }}
        }}
    `;
    document.head.appendChild(toastStyles);

    // Trailer controls styles (play/pause, seek, volume, fullscreen overlay)
    const trailerControlsStyles = document.createElement('style');
    trailerControlsStyles.textContent = `
        .ht-controls {{
            position: absolute;
            bottom: 0;
            left: 0;
            right: 0;
            display: flex;
            align-items: center;
            gap: 8px;
            padding: 36px 12px 10px;
            color: #fff;
            z-index: 2;
            opacity: 0;
            transition: opacity 0.2s ease;
            pointer-events: auto;
            font: 12px -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif;
            user-select: none;
            box-sizing: border-box;
        }}
        .ht-controls-bg {{
            position: absolute;
            inset: 0;
            background: linear-gradient(transparent, rgba(0, 0, 0, 0.78));
            pointer-events: none;
            z-index: -1;
        }}
        .ht-controls.visible {{ opacity: 1; }}
        .ht-control-btn {{
            flex: 0 0 auto;
            width: 28px;
            height: 28px;
            padding: 0;
            border: none;
            background: transparent;
            color: #fff;
            cursor: pointer;
            border-radius: 4px;
            display: flex;
            align-items: center;
            justify-content: center;
            transition: background 0.15s ease;
        }}
        .ht-control-btn:hover {{ background: rgba(255, 255, 255, 0.18); }}
        .ht-control-btn:active {{ background: rgba(255, 255, 255, 0.28); }}
        .ht-control-btn svg {{ width: 20px; height: 20px; display: block; }}
        .ht-time {{
            font-variant-numeric: tabular-nums;
            flex: 0 0 auto;
            min-width: 32px;
            text-align: center;
            text-shadow: 0 1px 2px rgba(0, 0, 0, 0.6);
        }}
        /* Seek + volume sliders use a 16px tall clickable area with a 4px
           visible track centred inside — so the visual line stays thin but
           the user has a comfortable hit zone to drag. */
        .ht-seek {{
            flex: 1 1 auto;
            -webkit-appearance: none;
            appearance: none;
            height: 16px;
            background: transparent;
            cursor: pointer;
            margin: 0;
            padding: 0;
            min-width: 40px;
            outline: none;
        }}
        .ht-seek::-webkit-slider-runnable-track {{
            height: 4px;
            background: rgba(255, 255, 255, 0.3);
            border-radius: 2px;
        }}
        .ht-seek::-moz-range-track {{
            height: 4px;
            background: rgba(255, 255, 255, 0.3);
            border-radius: 2px;
            border: none;
        }}
        .ht-seek::-webkit-slider-thumb {{
            -webkit-appearance: none;
            width: 12px;
            height: 12px;
            margin-top: -4px;
            border-radius: 50%;
            background: #00a4dc;
            border: none;
            cursor: pointer;
            box-shadow: 0 1px 3px rgba(0, 0, 0, 0.5);
        }}
        .ht-seek::-moz-range-thumb {{
            width: 12px;
            height: 12px;
            border-radius: 50%;
            background: #00a4dc;
            border: none;
            cursor: pointer;
            box-shadow: 0 1px 3px rgba(0, 0, 0, 0.5);
        }}
        .ht-volume-wrap {{
            display: flex;
            align-items: center;
            gap: 4px;
            flex: 0 0 auto;
        }}
        .ht-volume {{
            -webkit-appearance: none;
            appearance: none;
            width: 60px;
            height: 14px;
            background: transparent;
            cursor: pointer;
            margin: 0;
            padding: 0;
            outline: none;
        }}
        .ht-volume::-webkit-slider-runnable-track {{
            height: 4px;
            background: rgba(255, 255, 255, 0.3);
            border-radius: 2px;
        }}
        .ht-volume::-moz-range-track {{
            height: 4px;
            background: rgba(255, 255, 255, 0.3);
            border-radius: 2px;
            border: none;
        }}
        .ht-volume::-webkit-slider-thumb {{
            -webkit-appearance: none;
            width: 10px;
            height: 10px;
            margin-top: -3px;
            border-radius: 50%;
            background: #fff;
            border: none;
            cursor: pointer;
        }}
        .ht-volume::-moz-range-thumb {{
            width: 10px;
            height: 10px;
            border-radius: 50%;
            background: #fff;
            border: none;
            cursor: pointer;
        }}
        /* Invisible mask over the iframe — absorbs clicks/taps so YouTube's
           player doesn't show its native tap-feedback overlay. Mouse events
           still drive control visibility. Sits above the iframe but below
           the controls bar. */
        .ht-iframe-mask {{
            position: absolute;
            inset: 0;
            z-index: 1;
            background: transparent;
            pointer-events: auto;
            cursor: default;
        }}
        /* In fullscreen the iframe must fill the FS surface (override the
           inline transform/size set for the small preview). */
        :fullscreen iframe[id^=""youtube-preview-""] {{
            width: 100vw !important;
            height: 100vh !important;
            transform: none !important;
            clip-path: none !important; /* sized for the scaled-down preview */
            top: 0 !important;
            left: 0 !important;
        }}
        :fullscreen .ht-controls {{ opacity: 0; }}
        :fullscreen:hover .ht-controls,
        :fullscreen .ht-controls:hover {{ opacity: 1; }}
        /* Local <video> in fullscreen: letterbox to show the whole frame
           instead of cropping (it's object-fit:cover in the small preview). */
        :fullscreen .ht-local-video {{ object-fit: contain !important; }}
        /* The small preview's rounded corners are inline styles too. */
        .ht-preview:fullscreen {{ clip-path: none !important; border-radius: 0 !important; }}
        :fullscreen .ht-controls-bg {{ clip-path: none !important; }}
        /* Like the YouTube mask: without this, hover and clicks on the picture
           go through to the Jellyfin card underneath. */
        .ht-local-video {{ pointer-events: auto; }}
        /* While a preview is loading or fading out it is invisible and must
           not swallow clicks meant for the card below. */
        .ht-passthrough, .ht-passthrough * {{ pointer-events: none !important; }}
        /* Fix Position drag-to-move / drag-to-resize grips (#20). */
        .ht-move-grip, .ht-resize-grip {{
            position: absolute;
            z-index: 3; /* above the iframe mask (1) and controls bar (2) */
            pointer-events: auto;
            width: 26px;
            height: 26px;
            display: flex;
            align-items: center;
            justify-content: center;
            border-radius: 6px;
            background: rgba(0, 0, 0, 0.45);
            color: #fff;
            opacity: 0.35;
            transition: opacity 0.15s ease, background 0.15s ease;
        }}
        .ht-move-grip {{ top: 6px; left: 6px; cursor: grab; }}
        .ht-move-grip.ht-grabbing {{ cursor: grabbing; }}
        .ht-resize-grip {{ top: 6px; right: 6px; width: 22px; height: 22px; cursor: nesw-resize; }}
        .ht-move-grip:hover, .ht-resize-grip:hover {{ opacity: 1; background: rgba(0, 0, 0, 0.75); }}
        .ht-move-grip svg, .ht-resize-grip svg {{ width: 16px; height: 16px; display: block; }}
        :fullscreen .ht-move-grip, :fullscreen .ht-resize-grip {{ display: none; }}
    `;
    document.head.appendChild(trailerControlsStyles);

    // Progress indicator styles
    const progressStyles = document.createElement('style');
    progressStyles.textContent = `
        .hovertrailer-progress {{
            position: absolute;
            bottom: 0;
            left: 0;
            height: 3px;
            background: linear-gradient(90deg, #00a4dc, #00d4ff);
            border-radius: 0 2px 0 0;
            z-index: 1000;
            width: 0%;
            animation: hovertrailer-progress-fill linear forwards;
            box-shadow: 0 0 6px rgba(0, 164, 220, 0.6);
        }}
        @keyframes hovertrailer-progress-fill {{
            from {{ width: 0%; }}
            to {{ width: 100%; }}
        }}
    `;
    document.head.appendChild(progressStyles);

    function showToast(message, type = 'loading', duration = 0) {{
        if (!ENABLE_TOAST_NOTIFICATIONS) return;

        hideToast();

        const toast = document.createElement('div');
        toast.className = `hovertrailer-toast ${{type}}`;

        if (type === 'loading') {{
            const spinner = document.createElement('div');
            spinner.className = 'hovertrailer-toast-spinner';
            toast.appendChild(spinner);
        }}

        const text = document.createElement('span');
        text.textContent = message;
        toast.appendChild(text);

        document.body.appendChild(toast);
        currentToast = toast;

        // Trigger reflow for animation
        toast.offsetHeight;
        toast.classList.add('visible');

        log('Toast shown:', message, type);

        if (duration > 0) {{
            toastTimeout = setTimeout(() => {{
                hideToast();
            }}, duration);
        }}
    }}

    function hideToast() {{
        if (toastTimeout) {{
            clearTimeout(toastTimeout);
            toastTimeout = null;
        }}
        if (currentToast) {{
            const toastToRemove = currentToast;
            currentToast = null;
            toastToRemove.classList.remove('visible');
            setTimeout(() => {{
                if (toastToRemove.parentNode) {{
                    toastToRemove.parentNode.removeChild(toastToRemove);
                }}
            }}, 300);
            log('Toast hidden');
        }}
    }}

    function applyBackgroundBlur() {{
        if (BACKGROUND_BLUR_MODE === 'Off') return;

        let backdrop = document.getElementById('hover-trailer-backdrop');
        const isHalo = BACKGROUND_BLUR_MODE === 'Halo';
        const inflate = isHalo ? HALO_INFLATE : 0;
        if (!backdrop) {{
            backdrop = document.createElement('div');
            backdrop.id = 'hover-trailer-backdrop';
            // Halo: oversize the element so we can translate it on scroll
            // without exposing unblurred screen edges. Full mode stays exactly
            // viewport-sized.
            backdrop.style.cssText = `
                position: fixed;
                top: ${{-inflate}}px;
                left: ${{-inflate}}px;
                width: calc(100vw + ${{inflate * 2}}px);
                height: calc(100vh + ${{inflate * 2}}px);
                backdrop-filter: blur(20px);
                -webkit-backdrop-filter: blur(20px);
                background: rgba(0, 0, 0, 0.05);
                z-index: 9999;
                pointer-events: none;
                opacity: 0;
                transition: opacity 0.3s ease;
                will-change: transform;
            `;
            document.body.appendChild(backdrop);
        }}

        if (isHalo) {{
            // Render the mask ONCE with the cutout at the preview's current
            // viewport position, then keep it aligned with the preview by
            // translating the whole backdrop on scroll. The mask never
            // regenerates, so the GPU only does cheap composited translates
            // and the backdrop-filter never has to re-rasterize a new mask.
            renderHaloMask(backdrop);
            if (blurHaloScrollHandler !== null) {{
                window.removeEventListener('scroll', blurHaloScrollHandler, {{ capture: true }});
            }}
            blurHaloScrollHandler = () => {{ trackHaloPosition(backdrop); }};
            window.addEventListener('scroll', blurHaloScrollHandler, {{ passive: true, capture: true }});
        }} else {{
            backdrop.style.maskImage = '';
            backdrop.style.webkitMaskImage = '';
            backdrop.style.transform = '';
        }}

        setTimeout(() => {{ backdrop.style.opacity = '1'; }}, 10);
        log('Background blur applied (' + BACKGROUND_BLUR_MODE + ')');
    }}

    // Renders the halo SVG mask. The mask is a single blurred white rect
    // centred on the preview — no inner cutout. The preview container itself
    // (z-index 10000, opaque background) sits in front of the backdrop and
    // covers the blur naturally where the video is, so the halo can never
    // visually misalign with the trailer edge. Coordinates are in the
    // inflated backdrop's local space ((HALO_INFLATE, HALO_INFLATE) → viewport
    // origin); trackHaloPosition translates the backdrop on scroll.
    function renderHaloMask(backdrop) {{
        if (!currentPreview) return;
        const rect = currentPreview.getBoundingClientRect();
        blurHaloAnchorLeft = rect.left;
        blurHaloAnchorTop = rect.top;
        blurHaloAnchorWidth = rect.width;
        blurHaloAnchorHeight = rect.height;
        const W = window.innerWidth;
        const H = window.innerHeight;
        const CW = W + HALO_INFLATE * 2;
        const CH = H + HALO_INFLATE * 2;
        const r = BACKGROUND_BLUR_FALLOFF_RADIUS;
        const blurStd = Math.max(1, Math.round(r / 3));
        const vL = Math.round(rect.left + HALO_INFLATE);
        const vT = Math.round(rect.top + HALO_INFLATE);
        const vW = Math.round(rect.width);
        const vH = Math.round(rect.height);
        const br = PREVIEW_BORDER_RADIUS;
        const svg = `<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 ${{CW}} ${{CH}}' preserveAspectRatio='none'><defs><filter id='b' x='-50%' y='-50%' width='200%' height='200%'><feGaussianBlur stdDeviation='${{blurStd}}'/></filter></defs><rect width='100%' height='100%' fill='black'/><rect x='${{vL - r}}' y='${{vT - r}}' width='${{vW + 2 * r}}' height='${{vH + 2 * r}}' rx='${{br + r}}' ry='${{br + r}}' fill='white' filter='url(#b)'/></svg>`;
        const url = `url(""data:image/svg+xml;utf8,${{encodeURIComponent(svg)}}"")`;
        backdrop.style.maskImage = url;
        backdrop.style.webkitMaskImage = url;
        backdrop.style.maskMode = 'luminance';
        backdrop.style.webkitMaskMode = 'luminance';
        backdrop.style.transform = 'translate3d(0, 0, 0)';
    }}

    // Cheap per-scroll update: read preview's current viewport position, set
    // a translate3d on the backdrop equal to the delta from where the mask
    // was anchored. If the delta exceeds the inflate buffer, re-render the
    // mask at the new position and reset the delta to zero.
    function trackHaloPosition(backdrop) {{
        if (!currentPreview) return;
        const rect = currentPreview.getBoundingClientRect();
        const dx = rect.left - blurHaloAnchorLeft;
        const dy = rect.top - blurHaloAnchorTop;
        // Size change (FitContent loadedmetadata, settings change) invalidates
        // the cutout dimensions — must re-render, can't translate.
        const sizeChanged = Math.abs(rect.width - blurHaloAnchorWidth) > 1
                         || Math.abs(rect.height - blurHaloAnchorHeight) > 1;
        if (sizeChanged || Math.abs(dx) > HALO_INFLATE * 0.6 || Math.abs(dy) > HALO_INFLATE * 0.6) {{
            renderHaloMask(backdrop);
        }} else {{
            backdrop.style.transform = `translate3d(${{Math.round(dx)}}px, ${{Math.round(dy)}}px, 0)`;
        }}
    }}

    // Everything that moves or resizes the preview other than page scroll
    // (card tracking, drag-move, drag-resize) must call this, or the halo
    // stays behind at the old spot until the next scroll event.
    function syncHalo() {{
        if (BACKGROUND_BLUR_MODE !== 'Halo') return;
        const backdrop = document.getElementById('hover-trailer-backdrop');
        if (backdrop) trackHaloPosition(backdrop);
    }}

    function removeBackgroundBlur() {{
        if (blurHaloScrollHandler !== null) {{
            window.removeEventListener('scroll', blurHaloScrollHandler, {{ capture: true }});
            blurHaloScrollHandler = null;
        }}
        const backdrop = document.getElementById('hover-trailer-backdrop');
        if (backdrop) {{
            // Drop the id right away: a preview that appears during the
            // 300 ms fade-out must build a fresh backdrop instead of reusing
            // this one, which the timer below is about to remove.
            backdrop.removeAttribute('id');
            backdrop.style.opacity = '0';
            setTimeout(() => {{
                if (backdrop.parentNode) {{
                    backdrop.parentNode.removeChild(backdrop);
                }}
            }}, 300);
            log('Background blur removed');
        }}
    }}

    function showProgressIndicator(card) {{
        if (!ENABLE_HOVER_PROGRESS_INDICATOR) return;
        // Nothing will start while the lock holds (issue #23), so promise nothing.
        if (ENABLE_PERSISTENT_PREVIEW && LOCK_TRAILER_WHILE_PLAYING && (currentPreview || previewPending)) return;
        hideProgressIndicator(card); // hover + focus, or focus moving within the card, must not stack bars
        const cardPosition = window.getComputedStyle(card).position;
        if (cardPosition === 'static') {{
            card.style.position = 'relative';
            card.dataset.hovertrailerPositionSet = 'true';
        }}
        const bar = document.createElement('div');
        bar.className = 'hovertrailer-progress';
        bar.style.animationDuration = `${{HOVER_DELAY}}ms`;
        card.appendChild(bar);
        log('Progress indicator shown on card');
    }}

    function hideProgressIndicator(card) {{
        if (!card) return;
        const bar = card.querySelector('.hovertrailer-progress');
        if (bar) {{
            bar.parentNode.removeChild(bar);
            log('Progress indicator hidden');
        }}
        if (card.dataset.hovertrailerPositionSet) {{
            card.style.position = '';
            delete card.dataset.hovertrailerPositionSet;
        }}
    }}

    function extractYouTubeVideoId(url) {{
        // Extract video ID from various YouTube URL formats
        const patterns = [
            /(?:youtube\.com\/watch\?v=|youtu\.be\/)([^&\?]+)/,
            /youtube\.com\/embed\/([^&\?]+)/,
            /youtube\.com\/v\/([^&\?]+)/
        ];

        for (const pattern of patterns) {{
            const match = url.match(pattern);
            if (match && match[1]) {{
                log('Extracted YouTube video ID:', match[1]);
                return match[1];
            }}
        }}

        log('Failed to extract video ID from URL:', url);
        return null;
    }}

    function createYouTubePreview(embedUrl, cardElement) {{
        // Create container div for the YouTube iframe
        const container = document.createElement('div');
        const iframe = document.createElement('iframe');

        // Get card position relative to viewport (needed for custom positioning)
        const cardRect = cardElement.getBoundingClientRect();
        const cardCenterX = cardRect.left + cardRect.width / 2;
        const cardCenterY = cardRect.top + cardRect.height / 2;

        // Calculate container size based on sizing mode
        let containerWidth, containerHeight;
        if (PREVIEW_SIZING_MODE === 'FitContent') {{
            // For fit content mode with YouTube (16:9 aspect ratio)
            // Apply the same logic as local videos
            const youtubeAspectRatio = 16 / 9;  // YouTube standard aspect ratio
            const cardAspectRatio = cardRect.width / cardRect.height;

            if (youtubeAspectRatio > cardAspectRatio) {{
                // Video is wider than card, fit to width
                containerWidth = cardRect.width;
                containerHeight = Math.round(cardRect.width / youtubeAspectRatio);
            }} else {{
                // Video is taller than card, fit to height
                containerHeight = cardRect.height;
                containerWidth = Math.round(cardRect.height * youtubeAspectRatio);
            }}

            // Apply percentage scaling
            containerWidth = Math.round(containerWidth * (PREVIEW_SIZE_PERCENTAGE / 100));
            containerHeight = Math.round(containerHeight * (PREVIEW_SIZE_PERCENTAGE / 100));

            // Clamp to 90% of viewport, preserving aspect ratio. High % values on small
            // home-section cards otherwise overflow the screen entirely.
            const maxW = window.innerWidth * 0.9;
            const maxH = window.innerHeight * 0.9;
            const clampScale = Math.min(1, maxW / containerWidth, maxH / containerHeight);
            if (clampScale < 1) {{
                containerWidth = Math.round(containerWidth * clampScale);
                containerHeight = Math.round(containerHeight * clampScale);
            }}

            log(`YouTube FitContent dimensions: ${{containerWidth}}x${{containerHeight}} (${{PREVIEW_SIZE_PERCENTAGE}}% of calculated fit)`);
        }} else {{
            // Manual mode uses configured width/height
            containerWidth = PREVIEW_WIDTH;
            containerHeight = PREVIEW_HEIGHT;
        }}

        // Fix Position mode: a remembered drag-resize (#20) overrides the
        // computed size. Must run before the iframe scale calc below.
        if (PREVIEW_POSITIONING_MODE === 'Center') {{
            const sz = htFixedSize(containerWidth, containerHeight);
            containerWidth = sz.w; containerHeight = sz.h;
        }}

        // Calculate positioning based on positioning mode
        let containerStyles;
        if (PREVIEW_POSITIONING_MODE === 'Center') {{
            // Fix Position Mode (#20): percentage-anchored preset, or a
            // remembered drag position; either clamped to the viewport.
            containerStyles = `position: fixed; ${{htFixedPlacementCss(containerWidth, containerHeight)}}${{htContainerChrome(containerWidth, containerHeight)}}`;
        }} else if (PREVIEW_POSITIONING_MODE === 'AnchorToCard') {{
            // Anchor to card: position via translate3d and update each frame in
            // attachAnchorTracker so the preview follows the card on scroll.
            // PREVIEW_OFFSET_X/Y apply as a delta from the card center.
            const rawX = Math.round(cardRect.left + cardRect.width / 2 - containerWidth / 2 + PREVIEW_OFFSET_X);
            const rawY = Math.round(cardRect.top + cardRect.height / 2 - containerHeight / 2 + PREVIEW_OFFSET_Y);
            // Pin to Viewport keeps the preview fully on-screen by clamping
            // the anchor; otherwise honour the literal card-tethered position
            // (preview can clip at edges and scrolls off with its card).
            const pinned = ENABLE_ANCHOR_PIN_TO_VIEWPORT
                ? clampAnchorToViewport(rawX, rawY, containerWidth, containerHeight)
                : {{ x: rawX, y: rawY }};
            const anchorX = pinned.x;
            const anchorY = pinned.y;
            // top/left (not transform) — any transform on this container makes
            // its bottom-left corner refuse to clip in Chromium.
            containerStyles = `position: fixed; top: ${{anchorY}}px; left: ${{anchorX}}px;${{htContainerChrome(containerWidth, containerHeight)}}`;
        }} else {{
            // Custom: card-relative position with offsets.
            containerStyles = `position: fixed; top: calc(${{cardCenterY}}px + ${{PREVIEW_OFFSET_Y}}px); left: calc(${{cardCenterX}}px + ${{PREVIEW_OFFSET_X}}px); transform: translate(-50%, -50%);${{htContainerChrome(containerWidth, containerHeight)}}`;
        }}

        container.style.cssText = containerStyles;

        // Configure iframe for YouTube with proper attributes to prevent Error 153.
        // The iframe element itself is rendered at NATIVE_IFRAME_DIMS (e.g.
        // 1920×1080 for 'adaptive' / hd1080) and CSS-scaled down to fit the
        // container. This forces YouTube's adaptive bitrate selector to serve
        // HD because it reads the iframe's pixel dimensions. transform-origin
        // 0 0 keeps the scaled box anchored at top-left so it covers the
        // container exactly with no sub-pixel sliver (Bug 2 fix preserved).
        const scaleX = containerWidth / NATIVE_IFRAME_DIMS.w;
        const scaleY = containerHeight / NATIVE_IFRAME_DIMS.h;
        // clip-path on the container fails to clip the iframe at extreme
        // scale ratios (e.g. hd2160 = 3840×2160 native scaled to ~640px) —
        // Chromium's compositor renders the iframe in its own GPU layer
        // that escapes the parent's rounded clip. Applying clip-path on
        // the IFRAME ITSELF in pre-transform coordinates fixes this. The
        // radius must be scaled up by 1/scale so it lands at the user-set
        // PREVIEW_BORDER_RADIUS after the transform.
        const iframeClipRadius = Math.round(PREVIEW_BORDER_RADIUS / scaleX);
        iframe.style.cssText = `
            position: absolute;
            top: 0;
            left: 0;
            width: ${{NATIVE_IFRAME_DIMS.w}}px;
            height: ${{NATIVE_IFRAME_DIMS.h}}px;
            border: none;
            transform: scale(${{scaleX}}, ${{scaleY}});
            transform-origin: 0 0;
            clip-path: inset(0 round ${{iframeClipRadius}}px);
        `;
        iframe.width = NATIVE_IFRAME_DIMS.w;
        iframe.height = NATIVE_IFRAME_DIMS.h;
        // Set permission and security attributes BEFORE src so the initial
        // navigation commits with the Permissions Policy in effect (issue #16:
        // setting src first caused the first-hover autoplay on a fresh page
        // to be blocked because the iframe's allow='autoplay' delegation
        // wasn't applied when Chrome/Safari committed the navigation).
        iframe.id = 'youtube-preview-' + Date.now();
        iframe.allow = 'accelerometer; autoplay; clipboard-write; encrypted-media; fullscreen; gyroscope; picture-in-picture';
        iframe.setAttribute('allowfullscreen', '');
        iframe.setAttribute('referrerpolicy', 'strict-origin-when-cross-origin');
        iframe.setAttribute('frameborder', '0');
        iframe.dataset.pendingSrc = embedUrl;

        container.appendChild(iframe);

        // Always-on JS loop handler (replaces YouTube's loop=playlist
        // mechanism). Subscribes to playerInfo on iframe load and restarts
        // playback when the video reaches the end. Cleanup on hidePreview.
        const cleanupLoop = attachYouTubeLoopHandler(iframe);
        iframe.addEventListener('load', () => {{
            ytSubscribe(iframe);
            setTimeout(() => ytSubscribe(iframe), 500);
            setTimeout(() => ytSubscribe(iframe), 1500);
        }});
        container._htLoopCleanup = cleanupLoop;

        // Trailer controls overlay (issue #18). Server-side gating already
        // disabled this when persistent preview is off, so we don't re-check.
        if (ENABLE_TRAILER_CONTROLS) {{
            attachTrailerControls(container, iframe);
        }}

        log('Created YouTube preview iframe (src deferred until DOM attach):', embedUrl);

        // Set up YouTube IFrame API for volume and quality control
        // Since video starts muted, immediately unmute and set volume when ready
        iframe.addEventListener('load', () => {{
            // Use shorter delay since we're just setting volume and quality, not waiting for autoplay
            setTimeout(() => {{
                try {{
                    // Seed from the per-device saved volume/mute (#20), falling
                    // back to the configured PREVIEW_VOLUME on first use.
                    const savedVol = htEffectiveVolume();
                    const savedMuted = htEffectiveMuted();
                    const volumePercent = ENABLE_PREVIEW_AUDIO ? savedVol : 0;

                    // Set playback quality using IFrame API (2025 method)
                    if (REMOTE_VIDEO_QUALITY !== 'adaptive') {{
                        iframe.contentWindow.postMessage(JSON.stringify({{
                            event: 'command',
                            func: 'setPlaybackQuality',
                            args: [REMOTE_VIDEO_QUALITY]
                        }}), '*');
                        log('YouTube quality set to: ' + REMOTE_VIDEO_QUALITY);
                    }}

                    // Issue #16: Chrome/Safari pause a playing muted video when
                    // postMessage unMute fires without prior user activation,
                    // so keep muted until the document has sticky activation.
                    const hasUserActivation = !!(navigator.userActivation && navigator.userActivation.hasBeenActive);
                    // Always push the saved level first so an eventual unmute
                    // reveals it at the right volume (setVolume is safe while muted).
                    iframe.contentWindow.postMessage(JSON.stringify({{event:'command',func:'setVolume',args:[volumePercent]}}), '*');
                    if (volumePercent === 0 || savedMuted || !hasUserActivation) {{
                        log('YouTube iframe kept muted (volume=0, audio off, user-muted, or no activation yet)');
                    }} else {{
                        iframe.contentWindow.postMessage(JSON.stringify({{event:'command',func:'unMute',args:''}}), '*');
                        log('YouTube iframe unmuted and volume set to ' + volumePercent + '%');
                    }}
                }} catch (e) {{
                    log('Error setting YouTube volume/quality:', e);
                }}
            }}, 100); // Minimal delay for API readiness
        }});

        return container;
    }}

    // ── Direct-play probe for local trailers (#25) ─────────────────────────
    // Map Jellyfin's container/codec names onto a MIME type plus RFC 6381
    // codec string and ask the browser whether it can decode that combination.
    // Returns the type string when it can (→ ?static=true, seekable) or null
    // when it can't (→ server remux). Names not in the tables map to null on
    // purpose so anything exotic stays on the remux path, which still works.
    function htDirectPlayType(info) {{
        const mimeByContainer = {{ mp4: 'video/mp4', m4v: 'video/mp4', webm: 'video/webm', mkv: 'video/x-matroska' }};
        // Chromium only answers for the full VP9 string; plain 'vp9' yields ''.
        const videoRfc = {{ h264: 'avc1.640028', avc: 'avc1.640028', hevc: 'hvc1.1.6.L120.90', h265: 'hvc1.1.6.L120.90', vp8: 'vp8', vp9: 'vp09.00.10.08', av1: 'av01.0.08M.08' }};
        const audioRfc = {{ aac: 'mp4a.40.2', mp3: 'mp4a.6B', opus: 'opus', vorbis: 'vorbis', flac: 'flac', ac3: 'ac-3', eac3: 'ec-3' }};
        const container = (info.Container || '').toLowerCase();
        const vcodec = (info.VideoCodec || '').toLowerCase();
        const acodec = (info.AudioCodec || '').toLowerCase();
        const mime = mimeByContainer[container];
        const v = videoRfc[vcodec];
        if (!mime || !v) return null;
        // No browser decodes 10-bit H.264, and canPlayType can't tell.
        if ((vcodec === 'h264' || vcodec === 'avc') && info.VideoBitDepth > 8) return null;
        const a = acodec ? audioRfc[acodec] : '';
        if (acodec && !a) return null;
        const type = mime + '; codecs=""' + (a ? v + ', ' + a : v) + '""';
        let verdict = '';
        try {{ verdict = document.createElement('video').canPlayType(type); }} catch (e) {{ verdict = ''; }}
        return verdict ? type : null;
    }}

    function createVideoPreview(trailerPath, cardElement) {{
        // Create container div for the video
        const container = document.createElement('div');
        const video = document.createElement('video');

        // Get card position relative to viewport (needed for custom positioning)
        const cardRect = cardElement.getBoundingClientRect();
        const cardCenterX = cardRect.left + cardRect.width / 2;
        const cardCenterY = cardRect.top + cardRect.height / 2;

        // Calculate container size based on sizing mode
        let containerWidth, containerHeight;
        if (PREVIEW_SIZING_MODE === 'FitContent') {{
            // For fit content mode, start with card dimensions, will be adjusted when video loads
            containerWidth = cardRect.width;
            containerHeight = cardRect.height;
        }} else {{
            // Manual mode uses configured width/height
            containerWidth = PREVIEW_WIDTH;
            containerHeight = PREVIEW_HEIGHT;
        }}

        // Fix Position mode: a remembered drag-resize (#20) overrides the
        // computed size. Must run before the iframe scale calc below.
        if (PREVIEW_POSITIONING_MODE === 'Center') {{
            const sz = htFixedSize(containerWidth, containerHeight);
            containerWidth = sz.w; containerHeight = sz.h;
        }}

        // Calculate positioning based on positioning mode
        let containerStyles;
        if (PREVIEW_POSITIONING_MODE === 'Center') {{
            // Fix Position Mode (#20): percentage-anchored preset, or a
            // remembered drag position; either clamped to the viewport.
            containerStyles = `position: fixed; ${{htFixedPlacementCss(containerWidth, containerHeight)}}${{htContainerChrome(containerWidth, containerHeight)}}`;
        }} else if (PREVIEW_POSITIONING_MODE === 'AnchorToCard') {{
            // Anchor to card: position via top/left and update each frame in
            // attachAnchorTracker so the preview follows the card on scroll.
            // PREVIEW_OFFSET_X/Y apply as a delta from the card center.
            const rawX = Math.round(cardRect.left + cardRect.width / 2 - containerWidth / 2 + PREVIEW_OFFSET_X);
            const rawY = Math.round(cardRect.top + cardRect.height / 2 - containerHeight / 2 + PREVIEW_OFFSET_Y);
            // Pin to Viewport keeps the preview fully on-screen by clamping
            // the anchor; otherwise honour the literal card-tethered position
            // (preview can clip at edges and scrolls off with its card).
            const pinned = ENABLE_ANCHOR_PIN_TO_VIEWPORT
                ? clampAnchorToViewport(rawX, rawY, containerWidth, containerHeight)
                : {{ x: rawX, y: rawY }};
            const anchorX = pinned.x;
            const anchorY = pinned.y;
            // top/left (not transform) — any transform on this container makes
            // its bottom-left corner refuse to clip in Chromium.
            containerStyles = `position: fixed; top: ${{anchorY}}px; left: ${{anchorX}}px;${{htContainerChrome(containerWidth, containerHeight)}}`;
        }} else {{
            // Custom: card-relative position with offsets.
            containerStyles = `position: fixed; top: calc(${{cardCenterY}}px + ${{PREVIEW_OFFSET_Y}}px); left: calc(${{cardCenterX}}px + ${{PREVIEW_OFFSET_X}}px); transform: translate(-50%, -50%);${{htContainerChrome(containerWidth, containerHeight)}}`;
        }}

        // Apply the container styles
        container.style.cssText = containerStyles;

        // Style the video to fill the container
        video.style.cssText = `
            width: 100%;
            height: 100%;
            object-fit: cover;
        `;

        video.src = trailerPath;
        // Honor a persisted mute (#20) so a user who muted a YouTube preview
        // also gets a muted local trailer; default is config-driven.
        video.muted = !ENABLE_PREVIEW_AUDIO || htEffectiveMuted();
        video.loop = ENABLE_TRAILER_LOOP;
        video.preload = 'metadata';
        if (!ENABLE_TRAILER_LOOP) {{
            // Mirror the YouTube end-of-trailer behaviour: dismiss the
            // preview when the video finishes instead of leaving a frozen
            // last frame on screen (#19).
            video.addEventListener('ended', () => hidePreview());
        }}

        // Set volume from the per-device saved level (#20), falling back to
        // the configured PREVIEW_VOLUME (0-100 range converted to 0.0-1.0).
        // Also with preview audio off (muted above), so unmuting by hand
        // starts at the level the slider shows instead of 100%.
        video.volume = htEffectiveVolume() / 100.0;

        // Append video to container
        container.appendChild(video);

        // Local trailers get the same controls overlay as YouTube (#20),
        // wired straight to the <video> element. Same gating as the YouTube
        // path (requires persistent preview to be reachable).
        if (ENABLE_TRAILER_CONTROLS) {{
            attachVideoControls(container, video);
        }}

        return container;
    }}

    // ── Trailer controls (issue #18): play/pause, seek, volume, fullscreen ──
    // Icon set — inline SVG so we don't add an external dependency. Each
    // path is the standard Material-Symbols play / pause / volume / fullscreen
    // glyph, simplified for inline use.
    const ICON_PLAY     = `<svg viewBox=""0 0 24 24""><path d=""M8 5v14l11-7z"" fill=""currentColor""/></svg>`;
    const ICON_PAUSE    = `<svg viewBox=""0 0 24 24""><path d=""M6 19h4V5H6v14zm8-14v14h4V5h-4z"" fill=""currentColor""/></svg>`;
    const ICON_VOL      = `<svg viewBox=""0 0 24 24""><path d=""M3 9v6h4l5 5V4L7 9H3zm13.5 3c0-1.77-1.02-3.29-2.5-4.03v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z"" fill=""currentColor""/></svg>`;
    const ICON_VOL_MUTE = `<svg viewBox=""0 0 24 24""><path d=""M16.5 12c0-1.77-1.02-3.29-2.5-4.03v2.21l2.45 2.45c.03-.2.05-.41.05-.63zm2.5 0c0 .94-.2 1.82-.54 2.64l1.51 1.51C20.63 14.91 21 13.5 21 12c0-4.28-2.99-7.86-7-8.77v2.06c2.89.86 5 3.54 5 6.71zM4.27 3L3 4.27 7.73 9H3v6h4l5 5v-6.73l4.25 4.25c-.67.52-1.42.93-2.25 1.18v2.06c1.38-.31 2.63-.95 3.69-1.81L19.73 21 21 19.73l-9-9L4.27 3zM12 4L9.91 6.09 12 8.18V4z"" fill=""currentColor""/></svg>`;
    const ICON_FS_ENTER = `<svg viewBox=""0 0 24 24""><path d=""M7 14H5v5h5v-2H7v-3zm-2-4h2V7h3V5H5v5zm12 7h-3v2h5v-5h-2v3zM14 5v2h3v3h2V5h-5z"" fill=""currentColor""/></svg>`;
    const ICON_FS_EXIT  = `<svg viewBox=""0 0 24 24""><path d=""M5 16h3v3h2v-5H5v2zm3-8H5v2h5V5H8v3zm6 11h2v-3h3v-2h-5v5zm2-11V5h-2v5h5V8h-3z"" fill=""currentColor""/></svg>`;

    function fmtTime(secs) {{
        if (!isFinite(secs) || secs < 0) return '0:00';
        const m = Math.floor(secs / 60);
        const s = Math.floor(secs % 60).toString().padStart(2, '0');
        return m + ':' + s;
    }}

    // Send a YouTube IFrame Player API command via postMessage.
    // youtube-nocookie's player listens on its own contentWindow when
    // enablejsapi=1 is in the embed URL.
    function ytCommand(iframe, func, args) {{
        if (!iframe || !iframe.contentWindow) return;
        try {{
            iframe.contentWindow.postMessage(JSON.stringify({{
                event: 'command',
                func: func,
                args: args || []
            }}), '*');
        }} catch (e) {{
            log('ytCommand failed:', func, e);
        }}
    }}

    // YouTube ENDED handler. Subscribes to playerInfo and reacts when the
    // video reaches its end (playerState === 0). With ENABLE_TRAILER_LOOP
    // (default), the video restarts in place — replaces the legacy
    // &loop=1&playlist=... URL params that triggered YouTube's playlist
    // navigation UI (prev/pause/next icons in the centre). With looping
    // disabled (#19), the preview is dismissed instead so trailers don't
    // play forever. Returns a cleanup function for hidePreview.
    function attachYouTubeLoopHandler(iframe) {{
        const onMessage = (e) => {{
            if (!e.origin || e.origin.indexOf('youtube') === -1) return;
            if (e.source !== iframe.contentWindow) return;
            let data;
            try {{ data = JSON.parse(e.data); }} catch (_) {{ return; }}
            // The player reports unplayable videos (private, removed,
            // embedding disabled: codes 2/5/100/101/150) as onError. Without
            // this the preview kept showing YouTube's error page and, with
            // the issue-#23 lock on, blocked every other card until dismissed.
            if (data.event === 'onError') {{
                log('YouTube player error ' + data.info + ', dismissing preview');
                if (currentPreview && currentPreview.contains(iframe)) {{
                    hidePreview();
                    showToast('Trailer unavailable', 'error', 3000);
                }}
                return;
            }}
            if (data.event !== 'infoDelivery' || !data.info) return;
            if (data.info.playerState === 0) {{
                if (ENABLE_TRAILER_LOOP) {{
                    ytCommand(iframe, 'seekTo', [0, true]);
                    ytCommand(iframe, 'playVideo');
                }} else {{
                    hidePreview();
                }}
            }}
        }};
        window.addEventListener('message', onMessage);
        return () => window.removeEventListener('message', onMessage);
    }}

    // Subscribe to the YouTube playerInfo channel — the iframe will then
    // post 'infoDelivery' messages with currentTime/duration/playerState/
    // volume/muted/playbackQuality. YouTube sometimes ignores the very first
    // listening hint, so callers retry a few times after iframe load.
    function ytSubscribe(iframe) {{
        if (!iframe || !iframe.contentWindow) return;
        try {{
            iframe.contentWindow.postMessage(JSON.stringify({{
                event: 'listening',
                id: iframe.id,
                channel: 'playerInfo'
            }}), '*');
        }} catch (e) {{
            log('ytSubscribe failed:', e);
        }}
    }}

    // Build the controls bar inside the YouTube preview container, wire all
    // user interactions, subscribe to player state. Stores a cleanup
    // function on container._htControlsCleanup for hidePreview to call.
    function attachTrailerControls(container, iframe) {{
        // Invisible click absorber over the iframe — keeps clicks/taps from
        // reaching YouTube's player so its native tap-feedback overlay
        // (centre skip-back / play-pause / skip-forward icons) doesn't fire.
        // Mouse hover still drives controls visibility.
        const mask = document.createElement('div');
        mask.className = 'ht-iframe-mask';
        mask.addEventListener('click', (e) => e.stopPropagation());
        container.appendChild(mask);

        const controls = document.createElement('div');
        controls.className = 'ht-controls';
        // No background here — the gradient is painted on a dedicated
        // child div (.ht-controls-bg) below. Reason: when the controls
        // bar paints its OWN background, the bottom-left corner refuses
        // to clip in Chromium as soon as a form element (range input)
        // inside the bar gets hovered. Painting the bg on a sibling-less
        // child whose only job is the gradient sidesteps the bug.
        // innerHTML is safer than chained createElement here — strings are all
        // static, no user content interpolated.
        // Background div — same gradient as before, with its own clip-path
        // that handles the bottom corners. This is what survives the
        // Chromium hover-clip bug.
        const controlsBg = document.createElement('div');
        controlsBg.className = 'ht-controls-bg';
        controlsBg.style.clipPath = 'inset(0 round 0 0 ' + PREVIEW_BORDER_RADIUS + 'px ' + PREVIEW_BORDER_RADIUS + 'px)';
        controls.appendChild(controlsBg);

        controls.innerHTML +=
            '<button class=""ht-control-btn ht-play-pause"" type=""button"" aria-label=""Play/pause"">' + ICON_PAUSE + '</button>' +
            '<span class=""ht-time ht-current"">0:00</span>' +
            '<input type=""range"" class=""ht-seek"" min=""0"" max=""100"" value=""0"" step=""0.1"" aria-label=""Seek"">' +
            '<span class=""ht-time ht-duration"">0:00</span>' +
            '<div class=""ht-volume-wrap"">' +
            '<button class=""ht-control-btn ht-mute"" type=""button"" aria-label=""Mute/unmute"">' + ICON_VOL_MUTE + '</button>' +
            '<input type=""range"" class=""ht-volume"" min=""0"" max=""100"" value=""' + htEffectiveVolume() + '"" aria-label=""Volume"">' +
            '</div>' +
            '<button class=""ht-control-btn ht-fs"" type=""button"" aria-label=""Toggle fullscreen"">' + ICON_FS_ENTER + '</button>';
        container.appendChild(controls);

        const playPauseBtn = controls.querySelector('.ht-play-pause');
        const muteBtn      = controls.querySelector('.ht-mute');
        const fsBtn        = controls.querySelector('.ht-fs');
        const seekEl       = controls.querySelector('.ht-seek');
        const volEl        = controls.querySelector('.ht-volume');
        const curEl        = controls.querySelector('.ht-current');
        const durEl        = controls.querySelector('.ht-duration');

        let isPaused = false;
        let isMuted = true; // existing code starts muted until user activation
        let muteKnown = false; // true once infoDelivery reports authoritative muted state (#20)
        let isSeeking = false;
        let lastUserVolumeAt = 0;
        // Track whether the cursor is currently over any part of the preview
        // so the auto-reveal-then-hide sequence below doesn't dismiss the
        // bar out from under a user who's already hovering it (especially
        // on first hover, which lands inside the 2800 ms window).
        let mouseInPreview = false;

        // Auto-show controls on hover, fade out 350ms after mouse leaves
        let hideTimer = null;
        function showCtrls() {{
            if (hideTimer) {{ clearTimeout(hideTimer); hideTimer = null; }}
            controls.classList.add('visible');
        }}
        function hideCtrlsLater() {{
            if (document.fullscreenElement) return; // FS uses :hover via CSS
            if (mouseInPreview) return;             // user is interacting — don't hide
            if (hideTimer) clearTimeout(hideTimer);
            hideTimer = setTimeout(() => controls.classList.remove('visible'), 350);
        }}
        function onPreviewEnter() {{ mouseInPreview = true; showCtrls(); }}
        function onPreviewLeave() {{ mouseInPreview = false; hideCtrlsLater(); }}
        // mouseenter/leave on the mask + controls — iframe events don't
        // fire when the click absorber sits above it.
        mask.addEventListener('mouseenter', onPreviewEnter);
        mask.addEventListener('mouseleave', onPreviewLeave);
        iframe.addEventListener('mouseenter', onPreviewEnter);
        iframe.addEventListener('mouseleave', onPreviewLeave);
        controls.addEventListener('mouseenter', onPreviewEnter);
        controls.addEventListener('mouseleave', onPreviewLeave);
        // Brief reveal when the preview first appears so users discover the
        // bar. The auto-hide at 2800 ms only fires if the cursor isn't
        // currently inside the preview — otherwise the user would lose the
        // bar mid-interaction.
        setTimeout(showCtrls, 800);
        setTimeout(hideCtrlsLater, 2800);

        playPauseBtn.addEventListener('click', (e) => {{
            e.stopPropagation();
            ytCommand(iframe, isPaused ? 'playVideo' : 'pauseVideo');
        }});
        muteBtn.addEventListener('click', (e) => {{
            e.stopPropagation();
            const willMute = !isMuted;
            ytCommand(iframe, isMuted ? 'unMute' : 'mute');
            // Only persist once the player's real mute state is known, so a
            // click in the brief pre-infoDelivery window can't durably store
            // the wrong direction (#20).
            if (muteKnown) htWritePrefs({{ muted: willMute }});
        }});
        fsBtn.addEventListener('click', (e) => {{
            e.stopPropagation();
            if (document.fullscreenElement) {{
                document.exitFullscreen();
            }} else {{
                // requestFullscreen on the container (not the iframe) so the
                // controls bar stays inside the FS surface — the iframe is
                // resized to fill via the :fullscreen CSS rule.
                const req = container.requestFullscreen
                    ? container.requestFullscreen.bind(container)
                    : (container.webkitRequestFullscreen
                        ? container.webkitRequestFullscreen.bind(container)
                        : null);
                if (req) req().catch(err => log('FS request failed:', err));
            }}
        }});

        seekEl.addEventListener('pointerdown', () => {{ isSeeking = true; }});
        // 'change' does not fire when the thumb is released where it was
        // grabbed, so end the seek on release too or the bar stays frozen.
        ['pointerup', 'pointercancel'].forEach(type => seekEl.addEventListener(type, () => {{
            setTimeout(() => {{ isSeeking = false; }}, 100);
        }}));
        seekEl.addEventListener('input', (e) => {{
            e.stopPropagation();
            if (isSeeking) curEl.textContent = fmtTime(parseFloat(seekEl.value));
        }});
        seekEl.addEventListener('change', (e) => {{
            e.stopPropagation();
            const t = parseFloat(seekEl.value);
            ytCommand(iframe, 'seekTo', [t, true]);
            // Brief delay so the next infoDelivery doesn't snap the slider back
            setTimeout(() => {{ isSeeking = false; }}, 100);
        }});
        seekEl.addEventListener('click', (e) => e.stopPropagation());

        volEl.addEventListener('input', (e) => {{
            e.stopPropagation();
            const v = parseInt(volEl.value, 10);
            lastUserVolumeAt = Date.now();
            if (v > 0 && isMuted) ytCommand(iframe, 'unMute');
            ytCommand(iframe, 'setVolume', [v]);
            // Remember the manually-set level (and implied mute at 0) per
            // device (#20). localStorage writes are sync + cheap, no debounce.
            htWritePrefs({{ volume: v, muted: v === 0 }});
        }});
        volEl.addEventListener('click', (e) => e.stopPropagation());

        // Receive player info: state, time, volume, muted
        const onMessage = (e) => {{
            if (!e.origin || e.origin.indexOf('youtube') === -1) return;
            if (e.source !== iframe.contentWindow) return;
            let data;
            try {{ data = JSON.parse(e.data); }} catch (_) {{ return; }}
            if (data.event !== 'infoDelivery' || !data.info) return;
            const info = data.info;
            if (info.playerState !== undefined) {{
                const playing = (info.playerState === 1);
                isPaused = !playing;
                playPauseBtn.innerHTML = isPaused ? ICON_PLAY : ICON_PAUSE;
            }}
            if (info.duration !== undefined && info.duration > 0) {{
                if (parseFloat(seekEl.max) !== info.duration) seekEl.max = info.duration;
                durEl.textContent = fmtTime(info.duration);
            }}
            if (info.currentTime !== undefined && !isSeeking) {{
                seekEl.value = info.currentTime;
                curEl.textContent = fmtTime(info.currentTime);
            }}
            if (info.muted !== undefined) {{
                isMuted = !!info.muted;
                muteKnown = true;
                muteBtn.innerHTML = isMuted ? ICON_VOL_MUTE : ICON_VOL;
            }}
            if (info.volume !== undefined && Date.now() - lastUserVolumeAt > 500) {{
                if (parseInt(volEl.value, 10) !== info.volume) volEl.value = info.volume;
            }}
        }};
        window.addEventListener('message', onMessage);

        // Track fullscreen state — toggle FS icon, suppress one Escape after
        // exit so the persistent dismisser doesn't tear down the preview on
        // the same Escape press, and set recentFsExit to keep the resize
        // event that fires next from doing the same.
        const onFsChange = () => {{
            const isFs = !!document.fullscreenElement;
            fsBtn.innerHTML = isFs ? ICON_FS_EXIT : ICON_FS_ENTER;
            if (!isFs) {{
                suppressEscapeOnce = true;
                setTimeout(() => {{ suppressEscapeOnce = false; }}, 250);
                recentFsExit = true;
                setTimeout(() => {{ recentFsExit = false; }}, 600);
            }}
        }};
        document.addEventListener('fullscreenchange', onFsChange);

        // Subscribe to playerInfo channel after iframe loads. YouTube
        // sometimes drops the first listening hint — retry over the next
        // few seconds to be safe.
        const trySub = () => ytSubscribe(iframe);
        iframe.addEventListener('load', () => {{
            trySub();
            setTimeout(trySub, 500);
            setTimeout(trySub, 1500);
            setTimeout(trySub, 3500);
        }});

        // Cleanup hook called by hidePreview
        container._htControlsCleanup = () => {{
            window.removeEventListener('message', onMessage);
            document.removeEventListener('fullscreenchange', onFsChange);
            if (hideTimer) {{ clearTimeout(hideTimer); hideTimer = null; }}
            if (document.fullscreenElement === container) {{
                document.exitFullscreen().catch(() => {{}});
            }}
        }};
    }}

    // Local <video> controls (#20): the same overlay bar as the YouTube path,
    // but wired to the HTMLVideoElement API (play/pause, currentTime, duration,
    // volume, muted, fullscreen) instead of YouTube's postMessage channel.
    // Stores a cleanup function on container._htControlsCleanup for hidePreview.
    function attachVideoControls(container, video) {{
        video.classList.add('ht-local-video');

        const controls = document.createElement('div');
        controls.className = 'ht-controls';
        const controlsBg = document.createElement('div');
        controlsBg.className = 'ht-controls-bg';
        controlsBg.style.clipPath = 'inset(0 round 0 0 ' + PREVIEW_BORDER_RADIUS + 'px ' + PREVIEW_BORDER_RADIUS + 'px)';
        controls.appendChild(controlsBg);

        controls.innerHTML +=
            '<button class=""ht-control-btn ht-play-pause"" type=""button"" aria-label=""Play/pause"">' + ICON_PAUSE + '</button>' +
            '<span class=""ht-time ht-current"">0:00</span>' +
            '<input type=""range"" class=""ht-seek"" min=""0"" max=""100"" value=""0"" step=""0.1"" aria-label=""Seek"">' +
            '<span class=""ht-time ht-duration"">0:00</span>' +
            '<div class=""ht-volume-wrap"">' +
            '<button class=""ht-control-btn ht-mute"" type=""button"" aria-label=""Mute/unmute"">' + ICON_VOL_MUTE + '</button>' +
            '<input type=""range"" class=""ht-volume"" min=""0"" max=""100"" value=""' + htEffectiveVolume() + '"" aria-label=""Volume"">' +
            '</div>' +
            '<button class=""ht-control-btn ht-fs"" type=""button"" aria-label=""Toggle fullscreen"">' + ICON_FS_ENTER + '</button>';
        container.appendChild(controls);

        const playPauseBtn = controls.querySelector('.ht-play-pause');
        const muteBtn      = controls.querySelector('.ht-mute');
        const fsBtn        = controls.querySelector('.ht-fs');
        const seekEl       = controls.querySelector('.ht-seek');
        const volEl        = controls.querySelector('.ht-volume');
        const curEl        = controls.querySelector('.ht-current');
        const durEl        = controls.querySelector('.ht-duration');

        let isSeeking = false;
        let mouseInPreview = false;

        const isVidMuted = () => video.muted || video.volume === 0;
        playPauseBtn.innerHTML = video.paused ? ICON_PLAY : ICON_PAUSE;
        muteBtn.innerHTML = isVidMuted() ? ICON_VOL_MUTE : ICON_VOL;

        // Auto-show on hover, fade out 350ms after leaving (mirrors YouTube path).
        let hideTimer = null;
        function showCtrls() {{
            if (hideTimer) {{ clearTimeout(hideTimer); hideTimer = null; }}
            controls.classList.add('visible');
        }}
        function hideCtrlsLater() {{
            if (document.fullscreenElement) return;
            if (mouseInPreview) return;
            if (hideTimer) clearTimeout(hideTimer);
            hideTimer = setTimeout(() => controls.classList.remove('visible'), 350);
        }}
        function onPreviewEnter() {{ mouseInPreview = true; showCtrls(); }}
        function onPreviewLeave() {{ mouseInPreview = false; hideCtrlsLater(); }}
        // No click-absorbing mask here (a local <video> has no native overlay
        // to suppress), so hover is driven by the video element directly.
        video.addEventListener('mouseenter', onPreviewEnter);
        video.addEventListener('mouseleave', onPreviewLeave);
        controls.addEventListener('mouseenter', onPreviewEnter);
        controls.addEventListener('mouseleave', onPreviewLeave);
        setTimeout(showCtrls, 800);
        setTimeout(hideCtrlsLater, 2800);

        playPauseBtn.addEventListener('click', (e) => {{
            e.stopPropagation();
            if (video.paused) video.play().catch(() => {{}}); else video.pause();
        }});
        muteBtn.addEventListener('click', (e) => {{
            e.stopPropagation();
            const willMute = !isVidMuted();
            video.muted = willMute;
            htWritePrefs({{ muted: willMute }}); // remember explicit mute toggle (#20)
        }});
        fsBtn.addEventListener('click', (e) => {{
            e.stopPropagation();
            if (document.fullscreenElement) {{
                document.exitFullscreen();
            }} else {{
                const req = container.requestFullscreen
                    ? container.requestFullscreen.bind(container)
                    : (container.webkitRequestFullscreen
                        ? container.webkitRequestFullscreen.bind(container)
                        : null);
                if (req) req().catch(err => log('FS request failed:', err));
            }}
        }});

        seekEl.addEventListener('pointerdown', () => {{ isSeeking = true; }});
        // 'change' does not fire when the thumb is released where it was
        // grabbed, so end the seek on release too or the bar stays frozen.
        ['pointerup', 'pointercancel'].forEach(type => seekEl.addEventListener(type, () => {{
            setTimeout(() => {{ isSeeking = false; }}, 100);
        }}));
        seekEl.addEventListener('input', (e) => {{
            e.stopPropagation();
            if (isSeeking) curEl.textContent = fmtTime(parseFloat(seekEl.value));
        }});
        seekEl.addEventListener('change', (e) => {{
            e.stopPropagation();
            const t = parseFloat(seekEl.value);
            if (isFinite(t)) video.currentTime = t;
            setTimeout(() => {{ isSeeking = false; }}, 100);
        }});
        seekEl.addEventListener('click', (e) => e.stopPropagation());

        volEl.addEventListener('input', (e) => {{
            e.stopPropagation();
            const v = parseInt(volEl.value, 10);
            video.volume = Math.min(1, Math.max(0, v / 100));
            if (v > 0) video.muted = false;
            htWritePrefs({{ volume: v, muted: v === 0 }}); // per-device (#20)
        }});
        volEl.addEventListener('click', (e) => e.stopPropagation());

        // Reflect the element's own state into the bar.
        function syncPlay() {{ playPauseBtn.innerHTML = video.paused ? ICON_PLAY : ICON_PAUSE; }}
        function syncMeta() {{
            // Jellyfin's /stream can report a non-finite duration (remux/no
            // known length). When the length is unknown there's nothing to
            // seek against, so hide the seek bar + time labels — but with
            // visibility:hidden so the seek's flex:1 still spaces the bar
            // (play stays left, volume/fullscreen stay right).
            // Likewise a stream that reports a duration but no seekable
            // range (the server remux answers Accept-Ranges: none) would
            // only let the slider snap back to 0:00 on every click (#25).
            const d = video.duration;
            const seekableEnd = video.seekable && video.seekable.length ? video.seekable.end(video.seekable.length - 1) : 0;
            const known = !!(d && isFinite(d) && d > 0 && seekableEnd > 0);
            if (known && parseFloat(seekEl.max) !== d) seekEl.max = d;
            durEl.textContent = known ? fmtTime(d) : '0:00';
            const vis = known ? 'visible' : 'hidden';
            seekEl.style.visibility = vis;
            curEl.style.visibility = vis;
            durEl.style.visibility = vis;
        }}
        function syncTime() {{
            if (isSeeking) return;
            seekEl.value = video.currentTime;
            curEl.textContent = fmtTime(video.currentTime);
        }}
        function syncVol() {{ muteBtn.innerHTML = isVidMuted() ? ICON_VOL_MUTE : ICON_VOL; }}
        video.addEventListener('play', syncPlay);
        video.addEventListener('pause', syncPlay);
        video.addEventListener('loadedmetadata', syncMeta);
        video.addEventListener('durationchange', syncMeta);
        video.addEventListener('canplay', syncMeta);
        video.addEventListener('timeupdate', syncTime);
        video.addEventListener('volumechange', syncVol);
        syncMeta();

        const onFsChange = () => {{
            const isFs = !!document.fullscreenElement;
            fsBtn.innerHTML = isFs ? ICON_FS_EXIT : ICON_FS_ENTER;
            if (!isFs) {{
                suppressEscapeOnce = true;
                setTimeout(() => {{ suppressEscapeOnce = false; }}, 250);
                recentFsExit = true;
                setTimeout(() => {{ recentFsExit = false; }}, 600);
            }}
        }};
        document.addEventListener('fullscreenchange', onFsChange);

        container._htControlsCleanup = () => {{
            document.removeEventListener('fullscreenchange', onFsChange);
            if (hideTimer) {{ clearTimeout(hideTimer); hideTimer = null; }}
            if (document.fullscreenElement === container) {{
                document.exitFullscreen().catch(() => {{}});
            }}
        }};
    }}

    // AnchorToCard positioning: re-read the card's bounding rect every frame
    // and update the preview's translate3d so it tracks the card during scroll.
    // The loop self-terminates when the preview is torn down or the card
    // leaves the DOM. hidePreview() also cancels the rAF handle explicitly.
    function attachAnchorTracker(container, cardElement) {{
        // Core update: reads card rect and writes one transform string. Cheap.
        function update() {{
            if (currentPreview !== container || !cardElement.isConnected) return false;
            const cardRect = cardElement.getBoundingClientRect();
            const width = container.offsetWidth;
            const height = container.offsetHeight;
            const rawX = Math.round(cardRect.left + cardRect.width / 2 - width / 2 + PREVIEW_OFFSET_X);
            const rawY = Math.round(cardRect.top + cardRect.height / 2 - height / 2 + PREVIEW_OFFSET_Y);
            const pinned = ENABLE_ANCHOR_PIN_TO_VIEWPORT
                ? clampAnchorToViewport(rawX, rawY, width, height)
                : {{ x: rawX, y: rawY }};
            const anchorX = pinned.x;
            const anchorY = pinned.y;
            // Position via top/left (not transform) — see containerStyles
            // comment in createYouTubePreview: any transform on the
            // container breaks the bottom-left corner clip in Chromium.
            container.style.left = `${{anchorX}}px`;
            container.style.top = `${{anchorY}}px`;
            // Layout shifts (card images loading, scrollbar appearing) reposition
            // the preview off-scroll. The halo's scroll-only listener won't catch
            // these, so drive halo updates from the same frame the preview moves.
            syncHalo();
            return true;
        }}
        function tick() {{
            if (!update()) {{
                anchorTrackerRafId = null;
                return;
            }}
            anchorTrackerRafId = requestAnimationFrame(tick);
        }}
        // Scroll listener (capture-phase so we catch scroll on any inner
        // scrollable ancestor of the card, including Jellyfin's inner scroll
        // containers). Fires in sync with the browser's scroll pipeline, so
        // the transform updates on the same frame the content scrolls —
        // eliminates the visible drag seen when relying on rAF alone.
        anchorScrollHandler = () => {{ update(); }};
        window.addEventListener('scroll', anchorScrollHandler, {{ passive: true, capture: true }});
        anchorTrackerRafId = requestAnimationFrame(tick);
    }}

    // Fix Position Mode drag-to-move and drag-to-resize (#20). Adds a move
    // grip (top-left) and a resize grip (top-right) as pointer-events:auto
    // children that work with or without the controls bar. Position and size
    // are written to localStorage on release (as viewport fractions) and
    // restored on the next preview. innerEl is the YouTube iframe (whose CSS
    // scale must be re-derived on resize) or null for a local <video> that
    // already fills the container at 100%/100%. Pointer capture keeps the
    // gesture alive even while the cursor is over the YouTube iframe (a
    // separate browsing context that would otherwise swallow the events).
    function attachDragResize(container, innerEl) {{
        const ICON_MOVE = `<svg viewBox=""0 0 24 24""><path d=""M13 6v5h5V7.5L22.5 12 18 16.5V13h-5v5h3.5L12 22.5 7.5 18H11v-5H6v3.5L1.5 12 6 7.5V11h5V6H7.5L12 1.5 16.5 6H13z"" fill=""currentColor""/></svg>`;
        const ICON_RESIZE = `<svg viewBox=""0 0 24 24""><path d=""M22 9V2h-7l2.79 2.79-4.88 4.88 1.42 1.42 4.88-4.88L22 9zM4.79 22H11l-2.79-2.79 4.88-4.88-1.42-1.42-4.88 4.88L2 17v5z"" fill=""currentColor""/></svg>`;
        const moveGrip = document.createElement('div');
        moveGrip.className = 'ht-move-grip';
        moveGrip.title = 'Drag to move · double-click to reset';
        moveGrip.innerHTML = ICON_MOVE;
        const resizeGrip = document.createElement('div');
        resizeGrip.className = 'ht-resize-grip';
        resizeGrip.title = 'Drag to resize';
        resizeGrip.innerHTML = ICON_RESIZE;
        container.appendChild(moveGrip);
        container.appendChild(resizeGrip);

        // Switch the container from a preset anchor (which may use right/bottom
        // or a transform) to absolute top/left so px deltas apply cleanly.
        function anchorAbsolute() {{
            const r = container.getBoundingClientRect();
            container.style.transform = 'none';
            container.style.right = 'auto';
            container.style.bottom = 'auto';
            container.style.left = r.left + 'px';
            container.style.top = r.top + 'px';
            return r;
        }}

        // ── Move ──
        let mStartX, mStartY, mLeft, mTop, mMoved;
        function onMoveMove(e) {{
            if (e.clientX !== mStartX || e.clientY !== mStartY) mMoved = true;
            const c = clampAnchorToViewport(
                mLeft + (e.clientX - mStartX),
                mTop + (e.clientY - mStartY),
                container.offsetWidth, container.offsetHeight);
            container.style.left = c.x + 'px';
            container.style.top = c.y + 'px';
            syncHalo();
        }}
        // Shared teardown: runs on pointerup AND pointercancel (browser-stolen
        // gesture — context menu, focus loss, etc.) so the move listener is
        // always removed and htInteracting can't get stuck (a stuck flag would
        // otherwise suppress the next click-outside dismiss).
        function endMove(e) {{
            moveGrip.removeEventListener('pointermove', onMoveMove);
            moveGrip.removeEventListener('pointerup', endMove);
            moveGrip.removeEventListener('pointercancel', endMove);
            moveGrip.classList.remove('ht-grabbing');
            try {{ moveGrip.releasePointerCapture(e.pointerId); }} catch (_) {{}}
            // Skip persistence (and a detached-element rect) if the preview was
            // torn down mid-drag. A plain click on the grip is not a move and
            // must not pin the preview to its current spot.
            if (mMoved && container.isConnected && currentPreview === container) {{
                const r = container.getBoundingClientRect();
                htWritePrefs({{ posXPct: r.left / window.innerWidth, posYPct: r.top / window.innerHeight }});
            }}
            setTimeout(() => {{ htInteracting = false; }}, 50);
        }}
        moveGrip.addEventListener('pointerdown', (e) => {{
            e.preventDefault(); e.stopPropagation();
            htInteracting = true;
            moveGrip.classList.add('ht-grabbing');
            try {{ moveGrip.setPointerCapture(e.pointerId); }} catch (_) {{}}
            const r = anchorAbsolute();
            mStartX = e.clientX; mStartY = e.clientY; mLeft = r.left; mTop = r.top; mMoved = false;
            moveGrip.addEventListener('pointermove', onMoveMove);
            moveGrip.addEventListener('pointerup', endMove);
            moveGrip.addEventListener('pointercancel', endMove);
        }});
        moveGrip.addEventListener('click', (e) => e.stopPropagation());
        moveGrip.addEventListener('dblclick', (e) => {{
            e.preventDefault(); e.stopPropagation();
            htClearPlacement();
            hidePreview(); // next hover renders at the configured preset/size
        }});

        // ── Resize (aspect-locked to the horizontal drag) ──
        // The grip is the top-right corner, so the bottom-left one stays put.
        // Growing downward pushed the controls bar of a bottom-pinned preview
        // off-screen.
        let rStartX, rStartW, rAspect, rLeft, rBottom;
        function onResizeMove(e) {{
            const minW = 160;
            let nw = rStartW + (e.clientX - rStartX);
            nw = Math.max(minW, Math.min(nw, window.innerWidth * 0.95));
            let nh = Math.round(nw / rAspect);
            if (nh > window.innerHeight * 0.95) {{
                nh = Math.round(window.innerHeight * 0.95);
                nw = Math.round(nh * rAspect);
            }}
            const c = clampAnchorToViewport(rLeft, rBottom - nh, nw, nh);
            container.style.width = nw + 'px';
            container.style.height = nh + 'px';
            container.style.left = c.x + 'px';
            container.style.top = c.y + 'px';
            if (innerEl) {{
                const sx = nw / NATIVE_IFRAME_DIMS.w;
                const sy = nh / NATIVE_IFRAME_DIMS.h;
                innerEl.style.transform = `scale(${{sx}}, ${{sy}})`;
                innerEl.style.clipPath = `inset(0 round ${{Math.round(PREVIEW_BORDER_RADIUS / sx)}}px)`;
            }}
            syncHalo();
        }}
        function endResize(e) {{
            resizeGrip.removeEventListener('pointermove', onResizeMove);
            resizeGrip.removeEventListener('pointerup', endResize);
            resizeGrip.removeEventListener('pointercancel', endResize);
            try {{ resizeGrip.releasePointerCapture(e.pointerId); }} catch (_) {{}}
            if (container.isConnected && currentPreview === container) {{
                const r = container.getBoundingClientRect();
                // Store width fraction + aspect (not a height fraction) so the
                // locked ratio survives a different-aspect viewport on restore.
                htWritePrefs({{ wPct: r.width / window.innerWidth, aspect: (r.width / r.height) || (16 / 9) }});
                // Resizing moves the top edge, so a remembered position has to
                // follow. Without one the preset anchor stays in charge.
                if (htSavedPosition(r.width, r.height)) {{
                    htWritePrefs({{ posXPct: r.left / window.innerWidth, posYPct: r.top / window.innerHeight }});
                }}
            }}
            setTimeout(() => {{ htInteracting = false; }}, 50);
        }}
        resizeGrip.addEventListener('pointerdown', (e) => {{
            e.preventDefault(); e.stopPropagation();
            htInteracting = true;
            try {{ resizeGrip.setPointerCapture(e.pointerId); }} catch (_) {{}}
            const r = anchorAbsolute();
            rStartX = e.clientX; rStartW = r.width; rAspect = (r.width / r.height) || (16 / 9);
            rLeft = r.left; rBottom = r.bottom;
            resizeGrip.addEventListener('pointermove', onResizeMove);
            resizeGrip.addEventListener('pointerup', endResize);
            resizeGrip.addEventListener('pointercancel', endResize);
        }});
        resizeGrip.addEventListener('click', (e) => e.stopPropagation());
    }}

    // Persistent-preview dismissers: a document-level click or Escape key
    // tears down the current preview. Listeners are attached when the preview
    // shows and removed in hidePreview. The click handler uses capture-phase
    // so cards' own click handlers still fire (they also tear down via
    // isPlaying + hidePreview in the card click listener).
    function attachPersistentDismissers() {{
        detachPersistentDismissers();
        const onClick = (e) => {{
            // Mid drag-move/resize (#20): a pointerup that lands outside the
            // preview must not be treated as a dismiss click.
            if (htInteracting) return;
            // Clicks on the preview itself (controls bar, container) must
            // not dismiss — only outside-clicks tear it down.
            if (currentPreview && currentPreview.contains(e.target)) return;
            hidePreview();
        }};
        const onKey = (e) => {{
            if (e.key !== 'Escape') return;
            // Browser handles Escape to exit fullscreen; don't double-fire.
            if (document.fullscreenElement) return;
            // Recently exited FS via Escape → swallow this one keypress
            // (set by the trailer-controls fullscreenchange listener).
            if (suppressEscapeOnce) {{ suppressEscapeOnce = false; return; }}
            hidePreview();
        }};
        document.addEventListener('click', onClick, true);
        document.addEventListener('keydown', onKey, true);
        persistentDismissHandlers = {{ click: onClick, keydown: onKey }};
    }}

    function detachPersistentDismissers() {{
        if (!persistentDismissHandlers) return;
        document.removeEventListener('click', persistentDismissHandlers.click, true);
        document.removeEventListener('keydown', persistentDismissHandlers.keydown, true);
        persistentDismissHandlers = null;
    }}

    function showPreview(element, itemId) {{
        if (isPlaying) return;

        // Issue #27: the hover/focus timer can outlive the card (navigated
        // away, page hidden). Never start a preview for a card that is gone.
        if (!htCardVisible(element)) {{
            log('Card no longer visible, skipping preview');
            hideProgressIndicator(element);
            return;
        }}

        // Issue #23: in persistent mode with the lock on, a trailer that is
        // already playing (currentPreview) OR still loading (previewPending)
        // is never torn down to start another card's trailer. Dwelling over a
        // different card no longer swaps — the user dismisses first (click
        // away / Escape). previewPending covers the network window because
        // currentPreview is only assigned after the fetch resolves below.
        if (ENABLE_PERSISTENT_PREVIEW && LOCK_TRAILER_WHILE_PLAYING && (currentPreview || previewPending)) {{
            // Clear the would-be card's progress ring so it doesn't falsely
            // promise a trailer that won't start (pass the transited card).
            hideProgressIndicator(element);
            return;
        }}

        // Lock off (or non-persistent): a new hover in persistent mode replaces
        // the old preview; otherwise an existing preview blocks a new one until
        // it is dismissed.
        if (currentPreview) {{
            if (ENABLE_PERSISTENT_PREVIEW && currentCardElement !== element) {{
                hidePreview();
            }} else {{
                hideProgressIndicator(element);
                return;
            }}
        }}

        hideProgressIndicator(currentCardElement || element);

        const myGeneration = ++previewGeneration;
        const abortController = new AbortController();
        if (currentAbortController) {{ currentAbortController.abort(); }}
        currentAbortController = abortController;
        previewPending = true; // intended fetch in flight (cleared on resolve/reject/hide)

        log('Showing preview for item:', itemId);

        // Show loading toast
        showToast('Loading trailer...', 'loading');

        // Get trailer info from API
        fetch(`${{API_BASE_URL}}/HoverTrailer/TrailerInfo/${{itemId}}`, {{ signal: abortController.signal }})
            .then(response => {{
                if (!response.ok) {{
                    if (response.status === 404) {{
                        throw new Error('NO_TRAILER');
                    }}
                    throw new Error('Trailer not found');
                }}
                return response.json();
            }})
            .then(trailerInfo => {{
                // Hide loading toast when trailer info received
                hideToast();
                // Fetch resolved: from here the lock holds via currentPreview
                // (assigned synchronously below), so release the pending flag.
                previewPending = false;

                // Check if preview was cancelled during fetch
                if (myGeneration !== previewGeneration || currentPreview || isPlaying) {{
                    log('Preview cancelled during fetch');
                    return;
                }}
                // Issue #27: the card may have been navigated away while the
                // TrailerInfo request was in flight.
                if (!htCardVisible(element)) {{
                    log('Card hidden during fetch, preview cancelled');
                    return;
                }}

                log('Creating video preview for trailer:', trailerInfo.Name);
                log('Trailer info received:', {{
                    id: trailerInfo.Id,
                    name: trailerInfo.Name,
                    path: trailerInfo.Path,
                    isRemote: trailerInfo.IsRemote,
                    trailerType: trailerInfo.TrailerType,
                    source: trailerInfo.Source
                }});

                // Determine video source based on trailer type
                let videoSource;
                let remuxSource = null;      // local trailers: server remux URL (fallback)
                let usedDirectPlay = false;  // local trailers: videoSource is the ?static=true stream
                if (trailerInfo.IsRemote) {{
                    // For remote YouTube trailers, convert to embed URL
                    const youtubeUrl = trailerInfo.Path;
                    log('Original YouTube URL:', youtubeUrl);

                    // Extract video ID from YouTube URL
                    const videoId = extractYouTubeVideoId(youtubeUrl);
                    if (videoId) {{
                        // Use youtube-nocookie.com to avoid Error 153 and privacy issues
                        // Enable JS API for volume control and quality setting
                        // ALWAYS start muted to prevent loud initial audio, then unmute via API

                        // Append &vq=... when the user pinned a specific tier.
                        // YouTube treats vq as a hint, not a contract, but combined
                        // with the NATIVE_IFRAME_DIMS sizing it nudges the player
                        // toward the requested quality. 'adaptive' is the default
                        // and lets YouTube fully decide based on bandwidth.
                        const vqParam = REMOTE_VIDEO_QUALITY !== 'adaptive'
                            ? `&vq=${{REMOTE_VIDEO_QUALITY}}`
                            : '';
                        // No &loop=1&playlist=... — that combo triggers
                        // YouTube's playlist navigation UI (prev/pause/next
                        // icons in the centre of the video) every time the
                        // single-video playlist boundary is hit. Loop is
                        // handled manually in attachYouTubeLoopHandler:
                        // when playerState === 0 (ENDED) we seekTo(0) +
                        // playVideo, which avoids the playlist UI entirely.
                        videoSource = `https://www.youtube-nocookie.com/embed/${{videoId}}?` +
                            `autoplay=1` +
                            `&mute=1` +                  // Always start muted to prevent loud audio spike
                            `&controls=0` +
                            `&playsinline=1` +           // Mobile compatibility
                            `&rel=0` +                   // No related videos
                            `&modestbranding=1` +        // Minimal branding
                            `&enablejsapi=1` +           // Enable JS API for volume and quality control
                            `&disablekb=1` +             // Suppress YouTube keyboard shortcut UI feedback
                            `&iv_load_policy=3` +        // No annotations / info cards
                            `&fs=0` +                    // No native fullscreen button (we provide our own)
                            vqParam;
                        log('Converted to YouTube nocookie embed URL:', videoSource);
                        log('Using youtube-nocookie.com to prevent Error 153');
                        log('YouTube quality: ' + REMOTE_VIDEO_QUALITY + ', Volume: ' + htEffectiveVolume() + '%');
                    }} else {{
                        log('Failed to extract YouTube video ID from:', youtubeUrl);
                        throw new Error('Invalid YouTube URL format');
                    }}
                }} else {{
                    // Local trailers and theme videos come from Jellyfin's
                    // stream endpoint. Without ?static=true the server pipes
                    // the file through ffmpeg on every hover (video copy,
                    // audio → AAC) and answers with Accept-Ranges: none, so
                    // the <video> cannot seek (#25). ?static=true serves the
                    // file untouched with byte ranges — seekable, no ffmpeg —
                    // but only makes sense when the browser can decode the
                    // file's container/codecs itself; otherwise stay on the
                    // remux, which at least gets AC3/DTS audio playing.
                    const directType = htDirectPlayType(trailerInfo);
                    remuxSource = `${{API_BASE_URL}}/Videos/${{trailerInfo.Id}}/stream`;
                    usedDirectPlay = !!directType;
                    videoSource = remuxSource + (directType ? '?static=true' : '');
                    if (directType) {{
                        log('Browser can direct-play local trailer (' + directType + '); using static stream');
                    }} else {{
                        log('Browser cannot direct-play local trailer (container=' + (trailerInfo.Container || '?') +
                            ', video=' + (trailerInfo.VideoCodec || '?') + ', audio=' + (trailerInfo.AudioCodec || '?') +
                            '); using server remux stream (not seekable)');
                    }}
                    log('Using Jellyfin stream endpoint for local trailer:', videoSource);
                }}

                const container = trailerInfo.IsRemote
                    ? createYouTubePreview(videoSource, element)
                    : createVideoPreview(videoSource, element);
                const video = container.querySelector(trailerInfo.IsRemote ? 'iframe' : 'video');

                // Set current preview and card element BEFORE registering event listeners
                // to avoid race conditions
                container.classList.add('ht-preview', 'ht-passthrough'); // passthrough until it is visible
                document.body.appendChild(container);
                currentPreview = container;
                currentCardElement = element;

                // A local trailer that fails to load never fires loadeddata,
                // so the container would stay invisible while still counting
                // as the current preview — and with the issue-#23 lock on it
                // silently blocked every further hover until the user clicked.
                // A failed direct-play gets one retry on the server remux;
                // anything else tears the preview down and says so.
                if (!trailerInfo.IsRemote) {{
                    let remuxTried = !usedDirectPlay;
                    video.addEventListener('error', () => {{
                        if (currentPreview !== container) return; // hidePreview's own src reset
                        const code = video.error ? video.error.code : '?';
                        if (!remuxTried) {{
                            remuxTried = true;
                            log('Direct-play of local trailer failed (code ' + code + '), retrying via server remux');
                            video.src = remuxSource;
                            video.load();
                            return;
                        }}
                        log('Local trailer failed to load (code ' + code + ')');
                        hidePreview();
                        showToast('Error loading trailer', 'error', 3000);
                    }});
                }}

                // Non-persistent previews live and die with their card's
                // mouseleave/focusout. If Jellyfin re-renders or hides the
                // card underneath (section refresh), those never fire and the
                // preview would be orphaned, so watch the card (issue #27).
                if (!ENABLE_PERSISTENT_PREVIEW) {{
                    clearInterval(cardWatchTimer);
                    cardWatchTimer = setInterval(() => {{
                        if (currentPreview === container && !htCardVisible(element)) {{
                            log('Card disappeared, hiding preview');
                            hidePreview();
                        }}
                    }}, 500);
                }}

                // AnchorToCard mode: start the rAF loop that keeps the preview
                // tethered to the card as the user scrolls. Runs for both
                // YouTube and local-video paths.
                if (PREVIEW_POSITIONING_MODE === 'AnchorToCard') {{
                    attachAnchorTracker(container, element);
                }}

                // Fix Position mode: enable drag-to-move / drag-to-resize (#20).
                // Pass the iframe (remote) so resize can re-derive its scale;
                // local <video> fills the container so null is fine. Gated on
                // persistence — without it the preview tears down on mouseleave
                // before the cursor can reach a grip, so they'd be dead UI.
                if (PREVIEW_POSITIONING_MODE === 'Center' && ENABLE_PERSISTENT_PREVIEW) {{
                    attachDragResize(container, trailerInfo.IsRemote ? video : null);
                }}

                // Persistent preview: install document-level listeners so the
                // user can dismiss via click or Escape while the cursor is off
                // the card.
                if (ENABLE_PERSISTENT_PREVIEW) {{
                    attachPersistentDismissers();
                }}

                // Issue #16: assign YouTube iframe src AFTER the iframe is
                // attached to the live document so Permissions Policy
                // ('allow=autoplay') is in effect when Chrome/Safari commit
                // the navigation. src was stashed in createYouTubePreview().
                if (trailerInfo.IsRemote && video && video.dataset.pendingSrc) {{
                    const pending = video.dataset.pendingSrc;
                    delete video.dataset.pendingSrc;
                    video.src = pending;
                }}

                if (trailerInfo.IsRemote) {{
                    // For YouTube iframe, show immediately and apply blur
                    log('YouTube iframe loaded, showing preview');
                    setTimeout(() => {{
                        if (currentPreview === container) {{
                            container.style.opacity = PREVIEW_OPACITY;
                            container.classList.remove('ht-passthrough');
                            applyBackgroundBlur();
                            log('YouTube preview visible');
                        }}
                    }}, 500); // Give iframe time to start loading
                }} else {{
                    // For local video, wait for loadeddata event
                    video.addEventListener('loadeddata', () => {{
                        if (currentPreview !== container) {{
                            log('Preview was cancelled before loadeddata');
                            return;
                        }}
                        log('Local video loadeddata event fired');
                        container.style.opacity = PREVIEW_OPACITY;
                        container.classList.remove('ht-passthrough');
                        applyBackgroundBlur();
                        video.play().catch(e => {{
                            log('Error playing local video:', e.name + ': ' + e.message);

                            if (e.name === 'NotAllowedError' && !video.muted) {{
                                log('Audio not allowed, falling back to muted playback');
                                video.muted = true;
                                video.play().catch(muteError => {{
                                    log('Even muted playback failed:', muteError.name + ': ' + muteError.message);
                                }});
                            }}
                        }});
                    }});
                }}

                // Handle video metadata load for fit content mode (only for local videos, not YouTube iframes)
                if (PREVIEW_SIZING_MODE === 'FitContent' && !trailerInfo.IsRemote) {{
                    video.addEventListener('loadedmetadata', () => {{
                        try {{
                            log('Video metadata loaded for FitContent mode');
                            // Check if preview is still active and card element exists
                            if (!currentPreview || !currentCardElement) {{
                                log('Preview was cancelled before loadedmetadata, skipping resize');
                                return;
                            }}

                            // A remembered drag-resize (#20) in Fix Position
                            // mode takes precedence over FitContent sizing.
                            if (PREVIEW_POSITIONING_MODE === 'Center' && htHasSavedSize()) {{
                                log('FitContent resize skipped — remembered drag-resize size in effect');
                                return;
                            }}

                            const cardRect = currentCardElement.getBoundingClientRect();
                            const videoAspectRatio = video.videoWidth / video.videoHeight;
                            const cardAspectRatio = cardRect.width / cardRect.height;

                            log(`Video dimensions: ${{video.videoWidth}}x${{video.videoHeight}} (aspect: ${{videoAspectRatio.toFixed(2)}})`);
                            log(`Card dimensions: ${{cardRect.width}}x${{cardRect.height}} (aspect: ${{cardAspectRatio.toFixed(2)}})`);

                            let newWidth, newHeight;
                            if (videoAspectRatio > cardAspectRatio) {{
                                // Video is wider than card, fit to width
                                newWidth = cardRect.width;
                                newHeight = Math.round(cardRect.width / videoAspectRatio);
                            }} else {{
                                // Video is taller than card, fit to height
                                newHeight = cardRect.height;
                                newWidth = Math.round(cardRect.height * videoAspectRatio);
                            }}

                            log(`Calculated fit dimensions: ${{newWidth}}x${{newHeight}}`);

                            // Apply percentage scaling to the fit dimensions
                            let scaledWidth = Math.round(newWidth * (PREVIEW_SIZE_PERCENTAGE / 100));
                            let scaledHeight = Math.round(newHeight * (PREVIEW_SIZE_PERCENTAGE / 100));

                            // Clamp to 90% of viewport, preserving aspect ratio.
                            const maxW = window.innerWidth * 0.9;
                            const maxH = window.innerHeight * 0.9;
                            const clampScale = Math.min(1, maxW / scaledWidth, maxH / scaledHeight);
                            if (clampScale < 1) {{
                                scaledWidth = Math.round(scaledWidth * clampScale);
                                scaledHeight = Math.round(scaledHeight * clampScale);
                            }}

                            container.style.width = scaledWidth + 'px';
                            container.style.height = scaledHeight + 'px';
                            // The remembered position was clamped for the size
                            // before the video's own dimensions were known.
                            const pos = PREVIEW_POSITIONING_MODE === 'Center' ? htSavedPosition(scaledWidth, scaledHeight) : null;
                            if (pos) {{
                                container.style.left = pos.x + 'px';
                                container.style.top = pos.y + 'px';
                            }}
                            log(`Applied ${{PREVIEW_SIZE_PERCENTAGE}}% scaling: ${{scaledWidth}}x${{scaledHeight}}`);
                            log('Adjusted container for fit content mode:', scaledWidth + 'x' + scaledHeight);
                        }} catch (error) {{
                            console.error('Error in FitContent loadedmetadata handler:', error);
                            log(`FitContent error: ${{error.message}}`);
                        }}
                    }});
                }}

                // Dismiss the preview on window resize. Trying to live-reposition
                // in AnchorToCard + Halo modes fights the rAF tracker and leaves
                // the halo mask stranded at old coords; a clean tear-down is what
                // the user asked for. The listener is removed in hidePreview.
                // Skip during fullscreen entry/exit — those fire resize but the
                // preview should obviously stay (issue #18).
                resizeHandler = () => {{
                    if (document.fullscreenElement) return;
                    if (recentFsExit) return; // exit-FS resize cleanup, not a real viewport change
                    hidePreview();
                }};
                window.addEventListener('resize', resizeHandler);

                log('Preview created for:', trailerInfo.Name);
            }})
            .catch(error => {{
                previewPending = false; // fetch settled (aborted or failed)
                if (error.name === 'AbortError') return;
                log('Error loading trailer:', error);
                if (error.message === 'NO_TRAILER') {{
                    showToast('No trailer found', 'error', 3000);
                }} else {{
                    showToast('Error loading trailer', 'error', 3000);
                }}
            }});
    }}

    function hidePreview() {{
        // Invalidate any in-flight fetch and abort it
        previewGeneration++;
        previewPending = false; // release the issue-#23 lock on dismiss
        htInteracting = false; // clear any stuck drag/resize state (#20)
        if (currentAbortController) {{
            currentAbortController.abort();
            currentAbortController = null;
        }}

        // Cancel the AnchorToCard rAF tracker BEFORE removing the preview
        // from the DOM, so the next frame's getBoundingClientRect on a stale
        // card/container doesn't fire.
        if (anchorTrackerRafId !== null) {{
            cancelAnimationFrame(anchorTrackerRafId);
            anchorTrackerRafId = null;
        }}
        if (anchorScrollHandler !== null) {{
            window.removeEventListener('scroll', anchorScrollHandler, {{ capture: true }});
            anchorScrollHandler = null;
        }}

        // Remove persistent-preview dismissers if any were installed.
        detachPersistentDismissers();

        if (cardWatchTimer !== null) {{
            clearInterval(cardWatchTimer);
            cardWatchTimer = null;
        }}

        // Always hide toast when hiding preview
        hideToast();

        // Always remove any leaked backdrop
        removeBackgroundBlur();

        if (currentPreview) {{
            log('Hiding preview');
            const previewToRemove = currentPreview;
            const videoToStop = previewToRemove.querySelector('video');
            const iframeToStop = previewToRemove.querySelector('iframe');

            // Tear down trailer controls listeners (postMessage, fullscreenchange)
            // and the always-on YouTube loop listener before removing the iframe
            // so we don't keep stale window listeners.
            if (typeof previewToRemove._htControlsCleanup === 'function') {{
                try {{ previewToRemove._htControlsCleanup(); }} catch (e) {{ log('controls cleanup error:', e); }}
            }}
            if (typeof previewToRemove._htLoopCleanup === 'function') {{
                try {{ previewToRemove._htLoopCleanup(); }} catch (e) {{ log('loop cleanup error:', e); }}
            }}

            // Stop video or iframe immediately
            if (videoToStop) {{
                log('Stopping video element');
                videoToStop.pause();
                videoToStop.src = '';
                videoToStop.load();
            }}

            if (iframeToStop) {{
                log('Removing iframe (YouTube)');
                // Don't set iframe.src='about:blank' — iframes are browsing
                // contexts, so that navigation pollutes the parent's session
                // history and breaks the browser Back button (issue #15).
                iframeToStop.remove();
            }}

            // Fade out animation
            currentPreview.style.opacity = '0';
            currentPreview.classList.add('ht-passthrough');

            // Clear references immediately to prevent race conditions
            currentPreview = null;
            currentCardElement = null;

            // Remove resize handler
            if (resizeHandler) {{
                window.removeEventListener('resize', resizeHandler);
                resizeHandler = null;
            }}

            // Remove DOM element after fade animation
            setTimeout(() => {{
                if (previewToRemove && previewToRemove.parentNode) {{
                    previewToRemove.parentNode.removeChild(previewToRemove);
                }}
            }}, 300);

        }}
    }}

    function attachHoverListeners() {{
        const itemCards = document.querySelectorAll(CARD_SELECTOR);
        let newCardsCount = 0;

        itemCards.forEach(card => {{
            // Skip if this card element already has listeners attached
            if (attachedCards.has(card)) return;

            const itemId = card.getAttribute('data-id') || card.getAttribute('data-itemid');
            if (!itemId) {{
                log('Warning: Found card without ID');
                return;
            }}

            // Mark this card element as having listeners
            attachedCards.add(card);
            newCardsCount++;

            card.addEventListener('mouseenter', (e) => {{
                if (isPlaying) return;

                clearTimeout(hoverTimeout);
                hoverTimeout = setTimeout(() => {{
                    showPreview(card, itemId);
                }}, HOVER_DELAY);
                showProgressIndicator(card);
            }});

            card.addEventListener('mouseleave', () => {{
                clearTimeout(hoverTimeout);
                hideProgressIndicator(card);
                // In persistent mode, any mouseleave keeps the existing preview
                // alive — even on a different card the user briefly hovered
                // before reaching HOVER_DELAY. Dismissal is click/Escape (and,
                // when the issue-#23 lock is off, hover-swap to another card).
                if (ENABLE_PERSISTENT_PREVIEW && currentPreview) {{
                    return;
                }}
                hidePreview();
            }});

            card.addEventListener('click', () => {{
                isPlaying = true;
                // Issue #27: cancel this card's pending hover/focus timer.
                // Otherwise a delay longer than the isPlaying window below
                // fires after Jellyfin has navigated to the details page.
                clearTimeout(hoverTimeout);
                hideProgressIndicator(card);
                hidePreview();
                setTimeout(() => {{ isPlaying = false; }}, 2000);
            }});

            // Optional: keyboard / D-pad focus also triggers the preview, for
            // TV browsers and spatial-navigation users. The card itself is
            // usually not focusable — Jellyfin's focusable element is an
            // anchor inside (.cardImageContainer.itemAction) — but focusin
            // bubbles, so the card-level listener catches descendant focus.
            // Gate on event.target's :focus-visible (not the card's) so a
            // mouse click that focuses the inner anchor does not re-fire.
            if (ENABLE_FOCUS_TRIGGER) {{
                card.addEventListener('focusin', (e) => {{
                    if (isPlaying) return;
                    const t = e.target;
                    if (t && typeof t.matches === 'function' && !t.matches(':focus-visible')) return;
                    clearTimeout(hoverTimeout);
                    hoverTimeout = setTimeout(() => {{
                        showPreview(card, itemId);
                    }}, HOVER_DELAY);
                    showProgressIndicator(card);
                }});

                card.addEventListener('focusout', (e) => {{
                    // Ignore focus moves to another descendant of the same card.
                    if (e.relatedTarget && card.contains(e.relatedTarget)) return;
                    clearTimeout(hoverTimeout);
                    hideProgressIndicator(card);
                    if (ENABLE_PERSISTENT_PREVIEW && currentPreview) return;
                    hidePreview();
                }});
            }}
        }});

        if (newCardsCount > 0) {{
            console.log(`[HoverTrailer] Attached hover listeners to ${{newCardsCount}} new cards`);
        }}
    }}

    // Issue #27: tear everything down when the user leaves the page or real
    // playback starts. Covers a pending hover timer, an in-flight fetch and a
    // visible preview. Without this a preview outlived in-app navigation and
    // its audio played over the episode the user started.
    function htTeardownAll(reason) {{
        clearTimeout(hoverTimeout);
        document.querySelectorAll('.hovertrailer-progress').forEach(bar => {{
            hideProgressIndicator(bar.parentElement);
        }});
        if (currentPreview || previewPending || document.getElementById('hover-trailer-backdrop')) {{
            log('Tearing down preview: ' + reason);
            hidePreview();
        }}
    }}
    // Jellyfin routes via the URL hash; popstate covers history.back().
    window.addEventListener('hashchange', () => htTeardownAll('navigation'));
    window.addEventListener('popstate', () => htTeardownAll('navigation'));
    // Media 'play' does not bubble, but capture-phase listeners on document
    // still see it. A video outside our preview starting playback (Jellyfin's
    // player, theme video) wins over the trailer. Audio is left alone so
    // background music changing tracks doesn't kill a trailer.
    document.addEventListener('play', (e) => {{
        const t = e.target;
        if (!(t instanceof HTMLVideoElement)) return;
        if (currentPreview && currentPreview.contains(t)) return;
        htTeardownAll('other media started playing');
    }}, true);

    // Initialize when DOM is ready
    if (document.readyState === 'loading') {{
        document.addEventListener('DOMContentLoaded', attachHoverListeners);
    }} else {{
        attachHoverListeners();
    }}

    // Re-attach listeners when navigation occurs (debounced)
    const observer = new MutationObserver((mutations) => {{
        // Check if any mutations added item cards (Movie, Series or Season)
        let hasItemCardChanges = false;
        for (const mutation of mutations) {{
            if (mutation.addedNodes.length > 0) {{
                for (const node of mutation.addedNodes) {{
                    if (node.nodeType === 1) {{ // Element node
                        // Check if it's an item card or contains item cards
                        if (node.matches && node.matches(CARD_SELECTOR)) {{
                            hasItemCardChanges = true;
                            break;
                        }}
                        if (node.querySelector && node.querySelector(CARD_SELECTOR)) {{
                            hasItemCardChanges = true;
                            break;
                        }}
                    }}
                }}
            }}
            if (hasItemCardChanges) break;
        }}

        // Only process if item cards were added
        if (hasItemCardChanges) {{
            // Debounce to prevent excessive re-attachment
            clearTimeout(mutationDebounce);
            mutationDebounce = setTimeout(() => {{
                log('DOM mutation detected, re-attaching listeners...');
                attachHoverListeners();
            }}, 500);
        }}
    }});

    observer.observe(document.body, {{
        childList: true,
        subtree: true
    }});

    log('HoverTrailer script initialized');
}})();
";
    }

    /// <summary>
    /// Determines the source of a remote trailer URL.
    /// </summary>
    /// <param name="url">The trailer URL to analyze.</param>
    /// <returns>A user-friendly source name.</returns>
    private static string GetTrailerSource(string? url)
    {
        if (string.IsNullOrEmpty(url))
            return "Unknown";

        try
        {
            var uri = new Uri(url);
            var host = uri.Host.ToLowerInvariant();

            return host switch
            {
                var h when h.Contains("youtube.com") || h.Contains("youtu.be") => "YouTube",
                var h when h.Contains("vimeo.com") => "Vimeo",
                var h when h.Contains("dailymotion.com") => "Dailymotion",
                var h when h.Contains("twitch.tv") => "Twitch",
                var h when h.Contains("facebook.com") => "Facebook",
                var h when h.Contains("instagram.com") => "Instagram",
                var h when h.Contains("tiktok.com") => "TikTok",
                _ => host
            };
        }
        catch (UriFormatException)
        {
            return "External";
        }
    }

    /// <summary>
    /// Generates a unique request ID for tracking purposes.
    /// </summary>
    /// <returns>A unique request identifier.</returns>
    private static string GenerateRequestId()
    {
        return $"REQ_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}";
    }
}

/// <summary>
/// Trailer types supported by the plugin.
/// </summary>
public enum TrailerType
{
    /// <summary>
    /// Local trailer file stored on the server.
    /// </summary>
    Local,

    /// <summary>
    /// Remote trailer (e.g., YouTube) referenced by Jellyfin.
    /// </summary>
    Remote,

    /// <summary>
    /// Trailer downloaded via yt-dlp.
    /// </summary>
    Downloaded,

    /// <summary>
    /// Theme video used as trailer fallback.
    /// </summary>
    ThemeVideo
}

/// <summary>
/// Trailer information model.
/// </summary>
public class TrailerInfo
{
    /// <summary>
    /// Gets or sets the trailer ID.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the trailer name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the trailer path or URL.
    /// </summary>
    public string? Path { get; set; }

    /// <summary>
    /// Gets or sets the runtime in ticks.
    /// </summary>
    public long? RunTimeTicks { get; set; }

    /// <summary>
    /// Gets or sets the duration in seconds (derived from RunTimeTicks).
    /// </summary>
    public int? Duration => RunTimeTicks.HasValue ? (int?)(RunTimeTicks.Value / TimeSpan.TicksPerSecond) : null;

    /// <summary>
    /// Gets or sets a value indicating whether the trailer has subtitles.
    /// </summary>
    public bool HasSubtitles { get; set; }

    /// <summary>
    /// Gets or sets the trailer type.
    /// </summary>
    public TrailerType TrailerType { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this is a remote trailer.
    /// </summary>
    public bool IsRemote { get; set; }

    /// <summary>
    /// Gets or sets the file container of a local trailer (extension without the dot, e.g. "mp4", "mkv").
    /// Null for remote trailers or when unknown.
    /// </summary>
    public string? Container { get; set; }

    /// <summary>
    /// Gets or sets the video codec of a local trailer as reported by Jellyfin (e.g. "h264", "vp9"). Null when unknown.
    /// </summary>
    public string? VideoCodec { get; set; }

    /// <summary>
    /// Gets or sets the video bit depth of a local trailer (8, 10, ...). Null when unknown.
    /// </summary>
    public int? VideoBitDepth { get; set; }

    /// <summary>
    /// Gets or sets the codec of the audio track a player would pick by default (e.g. "aac", "ac3"). Null when unknown or absent.
    /// </summary>
    public string? AudioCodec { get; set; }

    /// <summary>
    /// Gets or sets the trailer source description.
    /// </summary>
    public string Source { get; set; } = "Unknown";
}

/// <summary>
/// Movie trailer information model.
/// </summary>
public class MovieTrailerInfo
{
    /// <summary>
    /// Gets or sets the movie ID.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the movie name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the movie has a trailer.
    /// </summary>
    public bool HasTrailer { get; set; }

    /// <summary>
    /// Gets or sets the number of trailers.
    /// </summary>
    public int TrailerCount { get; set; }
}

/// <summary>
/// Hover trailer status model.
/// </summary>
public class HoverTrailerStatus
{
    /// <summary>
    /// Gets or sets a value indicating whether hover preview is enabled.
    /// </summary>
    public bool IsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the hover delay in milliseconds.
    /// </summary>
    public int HoverDelayMs { get; set; }
}