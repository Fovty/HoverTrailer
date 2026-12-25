using System;
using System.Linq;
using MediaBrowser.Model.Plugins;

namespace Fovty.Plugin.HoverTrailer.Configuration;

/// <summary>
/// The plugin settings.
/// </summary>
/// <remarks>
/// Jellyfin stores this class as XML. Renaming or removing a property drops the saved value, and a
/// property missing from an older file keeps the default given here.
/// </remarks>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets a value indicating whether previews are turned on.
    /// </summary>
    public bool EnableHoverPreview { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the client script is added to the web client. Read at server start.
    /// </summary>
    public bool InjectClientScript { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether movie cards have previews.
    /// </summary>
    public bool EnableForMovies { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether series cards have previews.
    /// </summary>
    public bool EnableForSeries { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether season cards have previews.
    /// </summary>
    public bool EnableForSeasons { get; set; } = true;

    /// <summary>
    /// Gets or sets what starts a preview: "Card" (pointing at the card) or "Button" (a small button on the card).
    /// </summary>
    public string HoverTriggerMode { get; set; } = "Card";

    /// <summary>
    /// Gets or sets how long the pointer has to rest before the preview starts, in milliseconds.
    /// </summary>
    public int HoverDelayMs { get; set; } = 1000;

    /// <summary>
    /// Gets or sets a value indicating whether keyboard or remote control focus also starts a preview.
    /// </summary>
    public bool EnableFocusTrigger { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a bar on the card shows the hover delay.
    /// </summary>
    public bool EnableHoverProgressIndicator { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether messages about loading and missing trailers are shown.
    /// </summary>
    public bool EnableToastNotifications { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the preview stays open when the pointer leaves the card.
    /// </summary>
    public bool EnablePersistentPreview { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether an open preview has to be closed before another card can
    /// start one. Only with <see cref="EnablePersistentPreview"/>.
    /// </summary>
    public bool LockTrailerWhilePlaying { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the preview has player controls. Only with
    /// <see cref="EnablePersistentPreview"/>, otherwise the pointer could not reach them.
    /// </summary>
    public bool EnableTrailerControls { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the controls include the title with a link to the details page.
    /// </summary>
    public bool ShowTrailerTitle { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether subtitles of local trailers are available.
    /// </summary>
    public bool EnableSubtitles { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether a trailer starts over when it ends. If not, the preview closes.
    /// </summary>
    public bool EnableTrailerLoop { get; set; } = true;

    /// <summary>
    /// Gets or sets how many seconds are skipped at the beginning of a trailer.
    /// </summary>
    public int TrailerStartSeconds { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a season without its own trailer plays the one of its series.
    /// </summary>
    public bool EnableSeasonSeriesFallback { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the theme video is played when there is no trailer.
    /// </summary>
    public bool EnableThemeVideoFallback { get; set; } = true;

    /// <summary>
    /// Gets or sets the position: "AnchorToCard" (over the card, scrolls with it), "Custom" (over the
    /// card, stays put) or "Center" (<see cref="PreviewFixedPosition"/>).
    /// </summary>
    public string PreviewPositioningMode { get; set; } = "AnchorToCard";

    /// <summary>
    /// Gets or sets the place on the screen for the mode "Center": "Center", "TopLeft", "TopRight", "BottomLeft" or "BottomRight".
    /// </summary>
    public string PreviewFixedPosition { get; set; } = "Center";

    /// <summary>
    /// Gets or sets the distance of the four corner positions from the screen edge, in percent of the screen.
    /// </summary>
    public int PreviewFixedMarginPercent { get; set; } = 3;

    /// <summary>
    /// Gets or sets the horizontal distance from the center of the card in pixels.
    /// </summary>
    public int PreviewOffsetX { get; set; }

    /// <summary>
    /// Gets or sets the vertical distance from the center of the card in pixels.
    /// </summary>
    public int PreviewOffsetY { get; set; } = -25;

    /// <summary>
    /// Gets or sets a value indicating whether a preview over a card stops at the screen edge instead of scrolling away.
    /// </summary>
    public bool EnableAnchorPinToViewport { get; set; }

    /// <summary>
    /// Gets or sets the size: "FitContent" (<see cref="PreviewSizePercentage"/>) or "Manual" (fixed width and height).
    /// </summary>
    public string PreviewSizingMode { get; set; } = "FitContent";

    /// <summary>
    /// Gets or sets the size relative to the card in percent.
    /// </summary>
    public int PreviewSizePercentage { get; set; } = 200;

    /// <summary>
    /// Gets or sets the width in pixels for the size "Manual".
    /// </summary>
    public int PreviewWidth { get; set; } = 300;

    /// <summary>
    /// Gets or sets the height in pixels for the size "Manual".
    /// </summary>
    public int PreviewHeight { get; set; } = 200;

    /// <summary>
    /// Gets or sets the opacity from 0 to 1.
    /// </summary>
    public double PreviewOpacity { get; set; } = 1.0;

    /// <summary>
    /// Gets or sets the corner radius in pixels.
    /// </summary>
    public int PreviewBorderRadius { get; set; } = 10;

    /// <summary>
    /// Gets or sets the blur behind the preview: "Off", "Full" or "Halo" (only around the preview).
    /// </summary>
    public string BackgroundBlurMode { get; set; } = "Halo";

    /// <summary>
    /// Gets or sets how far the halo reaches in pixels.
    /// </summary>
    public int BackgroundBlurFalloffRadius { get; set; } = 200;

    /// <summary>
    /// Gets or sets a value indicating whether previews start with sound.
    /// </summary>
    public bool EnablePreviewAudio { get; set; } = true;

    /// <summary>
    /// Gets or sets the volume in percent.
    /// </summary>
    public int PreviewVolume { get; set; } = 50;

    /// <summary>
    /// Gets or sets the quality requested from YouTube: "adaptive", "hd480", "hd720", "hd1080" or "hd2160".
    /// </summary>
    public string RemoteVideoQuality { get; set; } = "adaptive";

    /// <summary>
    /// Gets or sets a value indicating whether details are written to the server log and the browser console.
    /// </summary>
    public bool EnableDebugLogging { get; set; }

    /// <summary>
    /// Creates a copy in which every value is usable, so a value outside its range (edited by hand or
    /// left by an older version) is corrected instead of stopping the plugin.
    /// </summary>
    /// <returns>The corrected copy.</returns>
    public PluginConfiguration Sanitized()
    {
        var copy = (PluginConfiguration)MemberwiseClone();
        copy.HoverTriggerMode = OneOf(HoverTriggerMode, "Card", "Button");
        copy.HoverDelayMs = Math.Clamp(HoverDelayMs, 0, 10000);
        copy.TrailerStartSeconds = Math.Clamp(TrailerStartSeconds, 0, 120);
        copy.PreviewPositioningMode = OneOf(PreviewPositioningMode, "AnchorToCard", "Custom", "Center");
        copy.PreviewFixedPosition = OneOf(PreviewFixedPosition, "Center", "TopLeft", "TopRight", "BottomLeft", "BottomRight");
        copy.PreviewFixedMarginPercent = Math.Clamp(PreviewFixedMarginPercent, 0, 45);
        copy.PreviewOffsetX = Math.Clamp(PreviewOffsetX, -2000, 2000);
        copy.PreviewOffsetY = Math.Clamp(PreviewOffsetY, -2000, 2000);
        copy.PreviewSizingMode = OneOf(PreviewSizingMode, "FitContent", "Manual");
        copy.PreviewSizePercentage = Math.Clamp(PreviewSizePercentage, 50, 1500);
        copy.PreviewWidth = Math.Clamp(PreviewWidth, 200, 1920);
        copy.PreviewHeight = Math.Clamp(PreviewHeight, 110, 1080);
        copy.PreviewOpacity = double.IsNaN(PreviewOpacity) ? 1 : Math.Clamp(PreviewOpacity, 0.1, 1);
        copy.PreviewBorderRadius = Math.Clamp(PreviewBorderRadius, 0, 50);
        copy.BackgroundBlurMode = OneOf(BackgroundBlurMode, "Off", "Full", "Halo");
        copy.BackgroundBlurFalloffRadius = Math.Clamp(BackgroundBlurFalloffRadius, 50, 800);
        copy.PreviewVolume = Math.Clamp(PreviewVolume, 0, 100);
        copy.RemoteVideoQuality = OneOf(RemoteVideoQuality, "adaptive", "hd480", "hd720", "hd1080", "hd2160");
        return copy;
    }

    // Returns the matching option in its exact spelling, or the first one.
    private static string OneOf(string? value, params string[] options) =>
        options.FirstOrDefault(option => string.Equals(option, value, StringComparison.OrdinalIgnoreCase)) ?? options[0];
}
