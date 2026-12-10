using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropFlow.Api.Composition;
using PropFlow.Modules.PropertyAssets.Contracts;

namespace PropFlow.Api.Controllers;

[ApiController]
[Produces("application/json")]
public sealed class ResidentWeatherController(CurrentBuildingWeatherService weather) : ControllerBase
{
    [HttpGet("api/v1/resident/weather"), Authorize(Roles = "RESIDENT")]
    [ProducesResponseType(typeof(CurrentBuildingWeatherResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(403)]
    public async Task<ActionResult<CurrentBuildingWeatherResponse>> Get(CancellationToken ct) => Ok(await weather.GetAsync(ct));

    [HttpGet("api/v1/buildings/current/weather"), Authorize(Roles = "MANAGER,STAFF,ADMIN,ACCOUNTANT")]
    [ProducesResponseType(typeof(CurrentBuildingWeatherResponse), 200)]
    [ProducesResponseType(401), ProducesResponseType(403)]
    public Task<ActionResult<CurrentBuildingWeatherResponse>> GetForManagement(CancellationToken ct) => Get(ct);
}
