using De.Hochstaetter.HomeAutomationServer.Models.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace De.Hochstaetter.HomeAutomationServer.Controllers;

/// <summary>
/// The server's own <c>Settings.xml</c>, for the settings dialog of the client. Administrator in both directions:
/// the passwords of every connection are in what is read, and what is written decides whom the server lets in and
/// which devices it talks to.
/// </summary>
/// <remarks>
/// A write is taken up by the running server, as far as a running server can: <see cref="ServerSettingsService"/>
/// has the services concerned start again and answers with what is left - what failed, and what waits for the
/// server to start again. <see cref="Restart"/> is for the latter.
/// </remarks>
[ApiController]
[Route("api/[controller]")]
public class SettingsController(Settings settings, ServerSettingsService service, ILogger<SettingsController> logger, IHostApplicationLifetime lifetime) : ControllerBase
{
    [HttpGet]
    [ApiAuthorize(Roles = nameof(Roles.Administrator))]
    [ProducesResponseType<ServerSettings>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public IActionResult GetSettings()
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Server settings were read by {Username} from {Ip}", HttpContext.User.Identity!.Name, HttpContext.Connection.RemoteIpAddress);
        }

        return Ok(ServerSettingsMapper.ToDto(settings));
    }

    /// <summary>
    /// Writes the whole of the setup back to <c>Settings.xml</c> and has the running server take it up. What
    /// <see cref="ServerSettings"/> does not carry - the users, and the Toshiba session while its section and account
    /// stay - keeps the value the server holds; see <see cref="ServerSettingsMapper"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The file as it was is copied to <c>Settings.xml.bak</c> first - see <see cref="Settings.BackUp"/> for where
    /// that is. A write that cannot keep that copy changes nothing: it is the way back from a file the server does
    /// not start with, or cannot be reached with, and the validation cannot rule all of those out.
    /// </para>
    /// <para>
    /// The answer comes when the services whose settings changed have started again. It is 200 whatever came of
    /// that, because the file is saved either way; <see cref="ServerSettingsWriteResult"/> says what the running
    /// server could not take up and what needs a restart.
    /// </para>
    /// </remarks>
    [HttpPut]
    [ApiAuthorize(Roles = nameof(Roles.Administrator))]
    [ProducesResponseType<ServerSettingsWriteResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> SetSettings([FromBody] ServerSettings dto)
    {
        if (logger.IsEnabled(LogLevel.Warning))
        {
            logger.LogWarning("Server settings will be replaced by {Username} from {Ip}", HttpContext.User.Identity!.Name, HttpContext.Connection.RemoteIpAddress);
        }

        try
        {
            ServerSettingsMapper.Validate(dto);
        }
        catch (ServerSettingsRefusedException ex)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.LogError("Server settings were refused: {Reason}", ex.LogMessage);
            }

            return UnprocessableEntity(Helpers.GetProblemDetails(Loc.CannotSaveServerSettings, ex.Message));
        }

        try
        {
            var backup = await Settings.BackUpAsync(SqliteStoreBase.HistoryDirectory).ConfigureAwait(false);

            if (backup != null && logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("The previous server settings were copied to {FileName}", backup);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.LogError(ex, "Server settings were not saved: the previous file could not be copied to a backup");
            }

            return StatusCode(StatusCodes.Status500InternalServerError, Helpers.GetProblemDetails(Loc.CannotSaveServerSettings, ex.Message));
        }

        return Ok(await service.WriteAsync(dto).ConfigureAwait(false));
    }

    /// <summary>
    /// Stops the server, so that whoever runs it - Docker with <c>restart: always</c>, a service, systemd - starts
    /// it again: on the settings a running server cannot take up, see <see cref="ServerSettingsService.RestartOnly"/>.
    /// Where nothing restarts it, this is a shutdown: the dialog says so before it offers it. The answer goes out
    /// first; the stop begins a second later.
    /// </summary>
    /// <remarks>
    /// The process ends with <see cref="Program.RestartExitCode"/> rather than 0, so that a supervisor that only
    /// restarts what failed - systemd's <c>Restart=on-failure</c>, Docker's <c>restart: on-failure</c> - restarts
    /// this as well. To them, 0 is a server that was meant to stop.
    /// </remarks>
    [HttpPost("restart")]
    [ApiAuthorize(Roles = nameof(Roles.Administrator))]
    [ProducesResponseType<bool>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public IActionResult Restart()
    {
        if (logger.IsEnabled(LogLevel.Warning))
        {
            logger.LogWarning("The server was told to stop by {Username} from {Ip}, so that it starts again on the saved settings", HttpContext.User.Identity!.Name, HttpContext.Connection.RemoteIpAddress);
        }

        // What Program.Main returns once the host has stopped.
        Environment.ExitCode = Program.RestartExitCode;

        // Nobody awaits this, and nobody can: the response the caller is waiting for has to go out before the
        // host it came in on stops. There is nothing in it to fail that a caller could be told about.
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            lifetime.StopApplication();
        });

        return Ok(true);
    }
}
