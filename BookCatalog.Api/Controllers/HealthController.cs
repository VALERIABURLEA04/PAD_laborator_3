using BookCatalog.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BookCatalog.Api.Controllers;

[ApiController]
[Route("health")]
[Produces("application/json")]
public sealed class HealthController(
    IMongoClient mongo,
    IDistributedCache cache,
    IConfiguration configuration,
    BookSyncOptions syncOptions) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        try
        {
            using var mongoTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var redisTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            mongoTimeout.CancelAfter(TimeSpan.FromMilliseconds(configuration.GetValue("Health:MongoTimeoutMilliseconds", 5000)));
            redisTimeout.CancelAfter(TimeSpan.FromMilliseconds(configuration.GetValue("Health:RedisTimeoutMilliseconds", 3000)));
            var mongoPing = mongo.GetDatabase("admin").RunCommandAsync<BsonDocument>(
                new BsonDocument("ping", 1), cancellationToken: mongoTimeout.Token);
            var redisPing = cache.GetAsync("health:probe", redisTimeout.Token);
            await Task.WhenAll(mongoPing, redisPing);

            var instance = syncOptions.InstanceId;
            return Ok(new { status = "healthy", instance });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { status = "unhealthy" });
        }
    }
}
