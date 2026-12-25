using System;
using System.IO;
using System.Text.Json;
using Fovty.Plugin.HoverTrailer.Configuration;

namespace Fovty.Plugin.HoverTrailer.Services;

/// <summary>
/// Builds the script for the web client from the files in the Web directory.
/// </summary>
public static class ClientScript
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // Everything but the settings is the same for the lifetime of the server.
    private static readonly Lazy<string> _template = new(() => ReadResource("hovertrailer.js")
        .Replace("__HOVERTRAILER_STYLES__", JsonSerializer.Serialize(ReadResource("hovertrailer.css")), StringComparison.Ordinal));

    /// <summary>
    /// Creates the script for the given settings.
    /// </summary>
    /// <param name="config">The plugin configuration.</param>
    /// <param name="basePath">The base URL path of the server.</param>
    /// <returns>The script.</returns>
    public static string Create(PluginConfiguration config, string basePath)
    {
        config = config.Sanitized();
        var itemTypes = new (bool Enabled, string Type)[]
        {
            (config.EnableForMovies, "Movie"),
            (config.EnableForSeries, "Series"),
            (config.EnableForSeasons, "Season")
        };

        var settings = new
        {
            BasePath = basePath,
            Debug = config.EnableDebugLogging,
            ItemTypes = Array.ConvertAll(Array.FindAll(itemTypes, t => t.Enabled), t => t.Type),
            TriggerMode = config.HoverTriggerMode,
            HoverDelay = config.HoverDelayMs,
            FocusTrigger = config.EnableFocusTrigger,
            ProgressIndicator = config.EnableHoverProgressIndicator,
            Toasts = config.EnableToastNotifications,
            Persistent = config.EnablePersistentPreview,
            LockWhilePlaying = config.LockTrailerWhilePlaying,
            Controls = config.EnableTrailerControls,
            ShowTitle = config.ShowTrailerTitle,
            Loop = config.EnableTrailerLoop,
            StartSeconds = config.TrailerStartSeconds,
            PositioningMode = config.PreviewPositioningMode,
            FixedPosition = config.PreviewFixedPosition,
            FixedMarginPercent = config.PreviewFixedMarginPercent,
            OffsetX = config.PreviewOffsetX,
            OffsetY = config.PreviewOffsetY,
            PinToViewport = config.EnableAnchorPinToViewport,
            SizingMode = config.PreviewSizingMode,
            SizePercentage = config.PreviewSizePercentage,
            Width = config.PreviewWidth,
            Height = config.PreviewHeight,
            Opacity = config.PreviewOpacity,
            BorderRadius = config.PreviewBorderRadius,
            BlurMode = config.BackgroundBlurMode,
            BlurFalloffRadius = config.BackgroundBlurFalloffRadius,
            Audio = config.EnablePreviewAudio,
            Volume = config.PreviewVolume,
            RemoteVideoQuality = config.RemoteVideoQuality
        };
        return _template.Value.Replace("__HOVERTRAILER_CONFIG__", JsonSerializer.Serialize(settings, _jsonOptions), StringComparison.Ordinal);
    }

    private static string ReadResource(string name)
    {
        var assembly = typeof(ClientScript).Assembly;
        using var stream = assembly.GetManifestResourceStream($"Fovty.Plugin.HoverTrailer.Web.{name}")
            ?? throw new FileNotFoundException($"Embedded file {name} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
