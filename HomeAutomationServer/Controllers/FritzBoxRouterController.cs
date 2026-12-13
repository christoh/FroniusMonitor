using De.Hochstaetter.HomeAutomationServer.Models.Authorization;
using Microsoft.AspNetCore.Http;

namespace De.Hochstaetter.HomeAutomationServer.Controllers;

/// <summary>The FRITZ!Boxes themselves, with their public addresses, by device id. Not for guests: the addresses lead to the house.</summary>
[ApiController]
[Route("api/[controller]")]
public class FritzBoxRouterController(IDataControlService controlService, ILogger<FritzBoxRouterController> logger) : DeviceControllerBase(controlService, logger)
{
    [HttpGet]
    [ApiAuthorize(Roles = "User")]
    [ProducesResponseType<IDictionary<string, FritzBoxRouter>>(StatusCodes.Status200OK)]
    public IActionResult GetFritzBoxRouters() => GetDevices<FritzBoxRouter>();

    [HttpGet("{id}")]
    [ApiAuthorize(Roles = "User")]
    [ProducesResponseType<FritzBoxRouter>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public IActionResult GetFritzBoxRouter([FromRoute] string id) => GetDevice<FritzBoxRouter>(id);
}
