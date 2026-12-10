using System.Net.Http.Json;
using BookCatalog.Api.Models;
using Microsoft.Extensions.Caching.Distributed;
using MongoDB.Driver;

namespace BookCatalog.Api.Services;

public sealed class BookSyncWorker(
    IDistributedCache cache,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<BookSyncWorker> logger) : BackgroundService
{
    private readonly Dictionary<string, IMongoClient> _clients = new(StringComparer.Ordinal);
    private HashSet<string> _lastTargets = new(StringComparer.Ordinal);

    // Incremental synchronization: for every database we remember the highest SyncVersion already
    // processed (the watermark) and on each pass read only the books changed after it, instead of
    // every book from every database each second. A full comparison still runs periodically.
    private readonly Dictionary<string, long> _watermarks = new(StringComparer.Ordinal);
    private DateTimeOffset _lastFullPass = DateTimeOffset.MinValue;
    private readonly HashSet<string> _indexedDatabases = new(StringComparer.Ordinal);

    // SyncVersion is DateTime ticks; re-reading the last few seconds covers writes that committed
    // slightly out of order between API instances.
    private static readonly long SafetyWindowTicks = TimeSpan.FromSeconds(5).Ticks;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var configuredTargets = configuration.GetSection("Sync:Targets").Get<List<SyncTarget>>() ?? [];
        var discoveryUrl = configuration["Sync:DiscoveryUrl"]?.TrimEnd('/');
        if (configuredTargets.Count == 0 && string.IsNullOrWhiteSpace(discoveryUrl))
            throw new InvalidOperationException("Sync:Targets or Sync:DiscoveryUrl is required.");
        var serviceName = configuration["Sync:ServiceName"] ?? "bookcatalog-api";
        var http = httpClientFactory.CreateClient("sync-discovery");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var targets = configuredTargets.Count > 0
                    ? ConfiguredDatabases(configuredTargets)
                    : await DiscoverDatabasesAsync(http, discoveryUrl!, serviceName, stoppingToken);
                if (targets.Count > 1)
                {
                    var fullEvery = TimeSpan.FromSeconds(Math.Max(10, configuration.GetValue("Sync:FullPassSeconds", 300)));
                    var full = DateTimeOffset.UtcNow - _lastFullPass >= fullEvery ||
                               targets.Any(t => !_watermarks.ContainsKey(NameOf(t)));
                    if (full)
                    {
                        await ReconcileAsync(targets, stoppingToken);
                        _lastFullPass = DateTimeOffset.UtcNow;
                    }
                    else
                    {
                        await ReconcileChangesAsync(targets, stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Book synchronization failed; retrying.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }

    private List<IMongoCollection<Book>> ConfiguredDatabases(List<SyncTarget> targets)
    {
        var collections = new List<IMongoCollection<Book>>();
        foreach (var target in targets)
        {
            if (string.IsNullOrWhiteSpace(target.ConnectionString) || string.IsNullOrWhiteSpace(target.Database))
                throw new InvalidOperationException("Each Sync:Targets entry requires ConnectionString and Database.");
            if (!_clients.TryGetValue(target.ConnectionString, out var client))
            {
                client = new MongoClient(target.ConnectionString);
                _clients[target.ConnectionString] = client;
            }
            collections.Add(client.GetDatabase(target.Database).GetCollection<Book>("books"));
        }
        return collections;
    }

    // Every API registers its own database in Service Discovery, so a new API joins the
    // synchronization automatically; one that stops sending heartbeats is skipped until it returns.
    private async Task<List<IMongoCollection<Book>>> DiscoverDatabasesAsync(
        HttpClient http, string discoveryUrl, string serviceName, CancellationToken cancellationToken)
    {
        var instances = await http.GetFromJsonAsync<List<DiscoveredInstance>>(
            $"{discoveryUrl}/services?name={Uri.EscapeDataString(serviceName)}", cancellationToken) ?? [];

        var collections = new List<IMongoCollection<Book>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var instance in instances)
        {
            if (!string.Equals(instance.Status, "up", StringComparison.OrdinalIgnoreCase) ||
                instance.Metadata is null ||
                !instance.Metadata.TryGetValue("mongo", out var connection) ||
                !instance.Metadata.TryGetValue("database", out var database) ||
                string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(database))
            {
                continue;
            }

            if (!seen.Add($"{connection}|{database}")) continue;
            if (!_clients.TryGetValue(connection, out var client))
            {
                client = new MongoClient(connection);
                _clients[connection] = client;
            }
            collections.Add(client.GetDatabase(database).GetCollection<Book>("books"));
        }

        if (!seen.SetEquals(_lastTargets))
        {
            logger.LogInformation("Synchronizing {Count} databases: {Databases}.", collections.Count,
                string.Join(", ", collections.Select(c => c.CollectionNamespace.DatabaseNamespace.DatabaseName)));
            _lastTargets = seen;
        }
        return collections;
    }

    private async Task ReconcileAsync(
        List<IMongoCollection<Book>> targets,
        CancellationToken cancellationToken)
    {
        // A database that is down this round is skipped; it catches up on a later pass.
        var reads = await Task.WhenAll(targets.Select(collection => ReadAsync(collection, cancellationToken)));
        var available = reads.Where(r => r.Books is not null).ToArray();
        if (available.Length < 2) return;
        var collections = available.Select(r => r.Collection).ToArray();
        var snapshots = available.Select(r => r.Books!).ToArray();
        await ApplyLatestAsync(collections, snapshots, cancellationToken);

        foreach (var (collection, books) in collections.Zip(snapshots))
            _watermarks[NameOf(collection)] = books.Count == 0 ? 0 : books.Max(book => book.SyncVersion);
    }

    // Reads only the books whose SyncVersion is above each database's watermark, then compares
    // just those books across all databases. Typically a handful of documents instead of all of them.
    private async Task ReconcileChangesAsync(
        List<IMongoCollection<Book>> targets,
        CancellationToken cancellationToken)
    {
        foreach (var collection in targets) await EnsureIndexAsync(collection, cancellationToken);

        var changes = await Task.WhenAll(targets.Select(collection =>
        {
            var since = Math.Max(0, _watermarks.GetValueOrDefault(NameOf(collection)) - SafetyWindowTicks);
            return ReadAsync(collection, Builders<Book>.Filter.Gt(book => book.SyncVersion, since), cancellationToken);
        }));
        var changed = changes.Where(r => r.Books is not null).ToArray();
        // A database that did not answer misses this round; a full pass next time brings it up to date.
        if (changed.Length < targets.Count) _lastFullPass = DateTimeOffset.MinValue;
        var ids = changed.SelectMany(r => r.Books!).Select(book => book.Id).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) return;

        var reads = await Task.WhenAll(targets.Select(collection =>
            ReadAsync(collection, Builders<Book>.Filter.In(book => book.Id, ids), cancellationToken)));
        var available = reads.Where(r => r.Books is not null).ToArray();
        if (available.Length < targets.Count) _lastFullPass = DateTimeOffset.MinValue;
        if (available.Length < 2) return;

        await ApplyLatestAsync(
            available.Select(r => r.Collection).ToArray(),
            available.Select(r => r.Books!).ToArray(),
            cancellationToken);

        foreach (var (collection, books) in changed)
        {
            if (books!.Count == 0) continue;
            var name = NameOf(collection);
            _watermarks[name] = Math.Max(_watermarks.GetValueOrDefault(name), books.Max(book => book.SyncVersion));
        }
    }

    private async Task EnsureIndexAsync(IMongoCollection<Book> collection, CancellationToken cancellationToken)
    {
        if (!_indexedDatabases.Add(NameOf(collection))) return;
        try
        {
            await collection.Indexes.CreateOneAsync(new CreateIndexModel<Book>(
                Builders<Book>.IndexKeys.Ascending(book => book.SyncVersion)), cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _indexedDatabases.Remove(NameOf(collection));
            logger.LogDebug("Could not create the SyncVersion index on {Database}: {Message}", NameOf(collection), exception.Message);
        }
    }

    private static string NameOf(IMongoCollection<Book> collection) =>
        collection.CollectionNamespace.DatabaseNamespace.DatabaseName;

    private async Task ApplyLatestAsync(
        IMongoCollection<Book>[] collections,
        List<Book>[] snapshots,
        CancellationToken cancellationToken)
    {
        var latest = new Dictionary<string, Book>(StringComparer.Ordinal);
        foreach (var books in snapshots)
        {
            foreach (var book in books)
            {
                if (!latest.TryGetValue(book.Id, out var current) ||
                    CompareVersion(book, current) > 0)
                {
                    latest[book.Id] = book;
                }
            }
        }

        for (var index = 0; index < collections.Length; index++)
        {
            var localBooks = snapshots[index].ToDictionary(book => book.Id, StringComparer.Ordinal);
            foreach (var winner in latest.Values)
            {
                if (localBooks.TryGetValue(winner.Id, out var local) &&
                    CompareVersion(local, winner) >= 0)
                {
                    continue;
                }

                if (local is null)
                {
                    try
                    {
                        await collections[index].InsertOneAsync(
                            winner, cancellationToken: cancellationToken);
                    }
                    catch (MongoWriteException exception) when (
                        exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
                    {
                        // A concurrent write arrived after the snapshot; retry next pass.
                        continue;
                    }
                }
                else
                {
                    var filter = Builders<Book>.Filter.And(
                        Builders<Book>.Filter.Eq(book => book.Id, winner.Id),
                        Builders<Book>.Filter.Or(
                            Builders<Book>.Filter.Lt(book => book.SyncVersion, winner.SyncVersion),
                            Builders<Book>.Filter.Exists(book => book.SyncVersion, false),
                            Builders<Book>.Filter.And(
                                Builders<Book>.Filter.Eq(book => book.SyncVersion, winner.SyncVersion),
                                Builders<Book>.Filter.Lt(book => book.SyncOrigin, winner.SyncOrigin))));
                    var result = await collections[index].ReplaceOneAsync(
                        filter, winner, cancellationToken: cancellationToken);
                    if (result.MatchedCount == 0) continue;
                }
                var databaseName = collections[index].CollectionNamespace
                    .DatabaseNamespace.DatabaseName;
                await cache.RemoveAsync(
                    $"books:{databaseName}:{winner.Id}", cancellationToken);
                logger.LogInformation(
                    "Synchronized book {BookId} to {DatabaseName} at version {Version}.",
                    winner.Id, databaseName,
                    winner.SyncVersion);
            }
        }
    }

    private Task<(IMongoCollection<Book> Collection, List<Book>? Books)> ReadAsync(
        IMongoCollection<Book> collection, CancellationToken cancellationToken) =>
        ReadAsync(collection, FilterDefinition<Book>.Empty, cancellationToken);

    private async Task<(IMongoCollection<Book> Collection, List<Book>? Books)> ReadAsync(
        IMongoCollection<Book> collection, FilterDefinition<Book> filter, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(3, configuration.GetValue("Sync:ReadTimeoutSeconds", 3))));
            return (collection, await collection.Find(filter).ToListAsync(timeout.Token));
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug("Skipping {Database}: {Message}",
                collection.CollectionNamespace.DatabaseNamespace.DatabaseName, exception.Message);
            return (collection, null);
        }
    }

    private static int CompareVersion(Book left, Book right)
    {
        var version = left.SyncVersion.CompareTo(right.SyncVersion);
        return version != 0 ? version :
            StringComparer.Ordinal.Compare(left.SyncOrigin, right.SyncOrigin);
    }
}

internal sealed record DiscoveredInstance(string Id, string Status, Dictionary<string, string>? Metadata);
public sealed class SyncTarget
{
    public string ConnectionString { get; set; } = string.Empty;
    public string Database { get; set; } = string.Empty;
}
