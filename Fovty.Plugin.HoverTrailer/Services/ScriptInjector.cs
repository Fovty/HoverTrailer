using System;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Fovty.Plugin.HoverTrailer.Models;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Configuration;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Fovty.Plugin.HoverTrailer.Services;

/// <summary>
/// Adds the client script to Jellyfin's index.html, through the File Transformation plugin if it is
/// installed (no file is touched) or by editing the file.
/// </summary>
public static partial class ScriptInjector
{
    private static string _scriptTag = string.Empty;

    /// <summary>
    /// Gets how the script reaches the web client.
    /// </summary>
    public static InjectionState State { get; private set; } = InjectionState.Disabled;

    /// <summary>
    /// Gets the reason for <see cref="InjectionState.Failed"/>.
    /// </summary>
    public static string? Error { get; private set; }

    /// <summary>
    /// Sets up the injection. Failures are logged and reported through <see cref="State"/>; they never
    /// keep the plugin from loading, so its settings page stays reachable.
    /// </summary>
    /// <param name="enabled">Whether the script should be injected.</param>
    /// <param name="webPath">The directory of the web client.</param>
    /// <param name="configurationManager">The server configuration.</param>
    /// <param name="logger">The logger.</param>
    public static void Initialize(bool enabled, string? webPath, IServerConfigurationManager configurationManager, ILogger logger)
    {
        Error = null;
        State = InjectionState.Disabled;
        if (!enabled)
        {
            return;
        }

        try
        {
            // No version in the tag: updates would have to write the file again, and the script is revalidated anyway.
            _scriptTag = $"<script plugin=\"HoverTrailer\" src=\"{GetBasePath(configurationManager)}/HoverTrailer/ClientScript\" defer></script>";
            if (TryRegisterFileTransformation(logger))
            {
                State = InjectionState.FileTransformation;
                return;
            }

            UpdateIndexFile(webPath, logger);
            State = InjectionState.IndexFile;
        }
        catch (Exception ex)
        {
            State = InjectionState.Failed;
            Error = ex.Message;
            logger.LogError(ex, "Could not add the script to Jellyfin's index.html: {Message} Installing the File Transformation plugin avoids editing the file.", ex.Message);
        }
    }

    /// <summary>
    /// Gets the base URL path of the server.
    /// </summary>
    /// <param name="configurationManager">The server configuration.</param>
    /// <returns>The path with a leading slash, or an empty string.</returns>
    public static string GetBasePath(IServerConfigurationManager configurationManager)
    {
        var baseUrl = configurationManager.GetNetworkConfiguration().BaseUrl?.Trim('/');
        return string.IsNullOrEmpty(baseUrl) ? string.Empty : "/" + baseUrl;
    }

    /// <summary>
    /// Called by the File Transformation plugin through reflection whenever index.html is served.
    /// </summary>
    /// <param name="payload">The file contents.</param>
    /// <returns>The contents with the script tag.</returns>
    public static string TransformIndexHtml(PatchRequestPayload payload)
    {
        var contents = payload?.Contents ?? string.Empty;
        return AddScriptTag(contents) ?? contents;
    }

    private static bool TryRegisterFileTransformation(ILogger logger)
    {
        try
        {
            var register = AssemblyLoadContext.All
                .SelectMany(context => context.Assemblies)
                .FirstOrDefault(assembly => assembly.FullName?.Contains("FileTransformation", StringComparison.OrdinalIgnoreCase) ?? false)
                ?.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface")
                ?.GetMethod("RegisterTransformation");
            if (register is null)
            {
                return false;
            }

            var payload = new JObject
            {
                ["id"] = "82c71cde-a52b-44f1-a18e-d93eb6a35ed0",
                ["fileNamePattern"] = "index.html",
                ["callbackAssembly"] = typeof(ScriptInjector).Assembly.FullName,
                ["callbackClass"] = typeof(ScriptInjector).FullName,
                ["callbackMethod"] = nameof(TransformIndexHtml)
            };
            register.Invoke(null, [payload]);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not register with the File Transformation plugin, editing index.html instead");
            return false;
        }
    }

    private static void UpdateIndexFile(string? webPath, ILogger logger)
    {
        var indexFile = Path.Combine(webPath ?? string.Empty, "index.html");
        if (string.IsNullOrEmpty(webPath) || !File.Exists(indexFile))
        {
            throw new FileNotFoundException("The file was not found.");
        }

        var contents = File.ReadAllText(indexFile);
        var updated = AddScriptTag(contents) ?? throw new IOException("The file has no closing body tag.");
        if (string.Equals(contents, updated, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            File.WriteAllText(indexFile, updated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The tag of an older version with the same address loads the current script just as well.
            var address = _scriptTag[_scriptTag.IndexOf("src=", StringComparison.Ordinal)..];
            if (contents.Contains(address, StringComparison.Ordinal))
            {
                return;
            }

            throw;
        }

        logger.LogInformation("Updated the HoverTrailer script tag in {IndexFile}", indexFile);
    }

    private static string? AddScriptTag(string contents)
    {
        if (contents.Contains(_scriptTag, StringComparison.Ordinal))
        {
            return contents;
        }

        contents = ScriptTagRegex().Replace(contents, string.Empty);
        var bodyEnd = contents.LastIndexOf("</body>", StringComparison.Ordinal);
        return bodyEnd < 0 ? null : contents.Insert(bodyEnd, _scriptTag);
    }

    [GeneratedRegex("<script plugin=\"HoverTrailer\".*?></script>")]
    private static partial Regex ScriptTagRegex();
}
