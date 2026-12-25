using System;
using System.Linq;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using Fovty.Plugin.HoverTrailer.Configuration;
using Fovty.Plugin.HoverTrailer.Models;
using Fovty.Plugin.HoverTrailer.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Fovty.Plugin.HoverTrailer.Api;

/// <summary>
/// The endpoints used by the web client and the settings page.
/// </summary>
[ApiController]
[Authorize]
[Route("HoverTrailer")]
[Produces(MediaTypeNames.Application.Json)]
public class HoverTrailerController : ControllerBase
{
    private readonly ILogger<HoverTrailerController> _logger;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly IServerConfigurationManager _serverConfigurationManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="HoverTrailerController"/> class.
    /// </summary>
    /// <param name="logger">Instance of the <see cref="ILogger{HoverTrailerController}"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="mediaSourceManager">Instance of the <see cref="IMediaSourceManager"/> interface.</param>
    /// <param name="serverConfigurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    public HoverTrailerController(
        ILogger<HoverTrailerController> logger,
        ILibraryManager libraryManager,
        IUserManager userManager,
        IMediaSourceManager mediaSourceManager,
        IServerConfigurationManager serverConfigurationManager)
    {
        _logger = logger;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _mediaSourceManager = mediaSourceManager;
        _serverConfigurationManager = serverConfigurationManager;
    }

    private static PluginConfiguration Configuration => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>
    /// Gets the client script with the current settings.
    /// </summary>
    /// <returns>The script. It is empty while previews are turned off.</returns>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public FileContentResult GetClientScript()
    {
        var script = Configuration.EnableHoverPreview
            ? ClientScript.Create(Configuration, ScriptInjector.GetBasePath(_serverConfigurationManager))
            : "// HoverTrailer is turned off in the plugin settings.";
        var bytes = Encoding.UTF8.GetBytes(script);

        // The settings are part of the script. The browser keeps its copy but asks every time whether it
        // is still current, so a changed setting needs only a normal reload.
        Response.Headers.CacheControl = "no-cache";
        var hash = Convert.ToHexString(SHA256.HashData(bytes), 0, 8);
        return File(bytes, "text/javascript; charset=utf-8", lastModified: null, new EntityTagHeaderValue($"\"{hash}\""));
    }

    /// <summary>
    /// Gets the trailers of a movie, series or season the user has access to.
    /// </summary>
    /// <param name="itemId">The item id.</param>
    /// <returns>The best trailer, with the others in <see cref="TrailerInfo.Alternatives"/>.</returns>
    [HttpGet("TrailerInfo/{itemId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<TrailerInfo> GetTrailerInfo([FromRoute] Guid itemId)
    {
        // An API key belongs to no user and may see everything.
        var user = Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var userId) && userId != Guid.Empty
            ? _userManager.GetUserById(userId)
            : null;
        var item = itemId == Guid.Empty ? null : _libraryManager.GetItemById<BaseItem>(itemId, user);
        if (item is null)
        {
            return NotFound();
        }

        var trailers = new TrailerFinder(Configuration, _mediaSourceManager, user, _logger).Find(item);
        if (trailers.Count == 0)
        {
            return NotFound();
        }

        trailers[0].Alternatives = trailers.Skip(1).ToList();
        return trailers[0];
    }

    /// <summary>
    /// Gets the state of the plugin.
    /// </summary>
    /// <returns>The state.</returns>
    [HttpGet("Status")]
    [Authorize(Policy = Policies.RequiresElevation)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public PluginStatus GetStatus() => new(
        typeof(Plugin).Assembly.GetName().Version?.ToString() ?? string.Empty,
        ScriptInjector.State,
        ScriptInjector.Error,
        Configuration.Sanitized(),
        new PluginConfiguration());
}
