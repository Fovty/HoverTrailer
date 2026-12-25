using Fovty.Plugin.HoverTrailer.Configuration;

namespace Fovty.Plugin.HoverTrailer.Models;

/// <summary>
/// The state of the plugin, shown on its settings page.
/// </summary>
/// <param name="Version">The plugin version.</param>
/// <param name="Injection">How the client script gets into the web client.</param>
/// <param name="Error">Why the injection failed, if it did.</param>
/// <param name="Settings">The current settings with every value corrected to its allowed range.</param>
/// <param name="Defaults">The default settings, for the reset button.</param>
public record PluginStatus(string Version, InjectionState Injection, string? Error, PluginConfiguration Settings, PluginConfiguration Defaults);
