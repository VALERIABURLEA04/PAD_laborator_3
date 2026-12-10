using Microsoft.AspNetCore.Mvc;

namespace BookCatalog.Api.Controllers;

// Endpoint de verificare pentru livrarea continuă: după push, trebuie să apară singur în cloud.
[ApiController]
[Route("api/salut")]
public sealed class GreetingController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new
    {
        mesaj = "Salut",
        instanta = Response.Headers["X-Api-Instance"].ToString()
    });
}
