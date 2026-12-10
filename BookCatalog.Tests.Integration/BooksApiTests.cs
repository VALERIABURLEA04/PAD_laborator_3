using System.Net;
using System.Net.Http.Json;
using BookCatalog.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;

namespace BookCatalog.Tests.Integration;

// Teste de integrare: API-ul pornește în memorie, dar lucrează cu un MongoDB REAL.
// - în GitHub Actions, MongoDB rulează ca serviciu al job-ului (vezi .github/workflows/ci-cd.yml);
// - local: docker run -d --name mongo-test -p 27017:27017 mongo:8.0
// Adresa se poate schimba cu variabila de mediu MONGO_TEST_URI.
// Fiecare rulare folosește o bază nouă (bookcatalog_test_<guid>), ștearsă la final.
public class BooksApiTests
{
    private static readonly string MongoUri =
        Environment.GetEnvironmentVariable("MONGO_TEST_URI") ?? "mongodb://localhost:27017";

    private readonly string _databaseName = $"bookcatalog_test_{Guid.NewGuid():N}";
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private IMongoCollection<Book> _books = null!;
    private MongoClient _mongo = null!;

    [OneTimeSetUp]
    public async Task StartApiWithRealDatabase()
    {
        var uri = $"{MongoUri.TrimEnd('/')}/?serverSelectionTimeoutMS=5000";
        _mongo = new MongoClient(uri);
        _books = _mongo.GetDatabase(_databaseName).GetCollection<Book>("books");

        // Dacă MongoDB nu rulează, testele trebuie să pice cu un mesaj clar, nu să fie sărite.
        await _mongo.GetDatabase("admin").RunCommandAsync<MongoDB.Bson.BsonDocument>(
            new MongoDB.Bson.BsonDocument("ping", 1));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("MongoDb:ConnectionString", uri);
            builder.UseSetting("MongoDb:DatabaseName", _databaseName);
            builder.UseSetting("Redis:ConnectionString", "localhost:6379");
            builder.UseSetting("Redis:CacheTtlSeconds", "60");
            builder.UseSetting("Sync:Enabled", "true");
            builder.UseSetting("Sync:InstanceId", "test-api");
            builder.UseSetting("Discovery:Url", "");
            builder.UseSetting("Discovery:Address", "");

            // Baza de date rămâne reală; doar cache-ul Redis e înlocuit cu unul în memorie.
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDistributedCache>();
                services.AddDistributedMemoryCache();
            });
        });
        _client = _factory.CreateClient();
    }

    [OneTimeTearDown]
    public async Task DropTestDatabase()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        await _mongo.DropDatabaseAsync(_databaseName);
        _mongo.Dispose();
    }

    private static BookRequest NewBook(string title = "Bătrânul și marea") => new()
    {
        Title = title,
        Author = "Ernest Hemingway",
        PublishedYear = 1952,
        Description = "Carte creată de testele de integrare",
        Tags = ["test", "roman"]
    };

    private async Task<Book> CreateAsync(BookRequest request)
    {
        var response = await _client.PostAsJsonAsync("/api/books", request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created),
            await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Book>())!;
    }

    // 1. POST salvează cartea în MongoDB: o citim direct din bază, nu doar din răspunsul API-ului.
    [Test]
    public async Task Post_Saves_Book_In_MongoDb()
    {
        var created = await CreateAsync(NewBook());

        var stored = await _books.Find(b => b.Id == created.Id).FirstOrDefaultAsync();
        Assert.That(stored, Is.Not.Null, "cartea trebuie să existe în colecția books");
        Assert.That(stored!.Title, Is.EqualTo("Bătrânul și marea"));
        Assert.That(stored.Author, Is.EqualTo("Ernest Hemingway"));
        Assert.That(stored.SyncOrigin, Is.EqualTo("test-api"));
    }

    // 2. GET după id întoarce o carte scrisă direct în bază (fără să treacă prin POST).
    [Test]
    public async Task Get_Returns_Book_Inserted_Directly_In_MongoDb()
    {
        var book = new Book { Title = "Fiesta", Author = "Ernest Hemingway", PublishedYear = 1926 };
        await _books.InsertOneAsync(book);

        var response = await _client.GetAsync($"/api/books/{book.Id}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var returned = await response.Content.ReadFromJsonAsync<Book>();
        Assert.That(returned!.Title, Is.EqualTo("Fiesta"));
    }

    // 3. PUT modifică documentul din MongoDB.
    [Test]
    public async Task Put_Updates_Book_In_MongoDb()
    {
        var created = await CreateAsync(NewBook());
        var update = NewBook("Bătrânul și marea (ediție nouă)");
        update.PublishedYear = 2026;

        var response = await _client.PutAsJsonAsync($"/api/books/{created.Id}", update);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var stored = await _books.Find(b => b.Id == created.Id).FirstAsync();
        Assert.That(stored.Title, Is.EqualTo("Bătrânul și marea (ediție nouă)"));
        Assert.That(stored.PublishedYear, Is.EqualTo(2026));
    }

    // 4. DELETE marchează cartea ca ștearsă în bază (ca serviciul sync să propage ștergerea),
    //    iar API-ul nu o mai întoarce: GET dă 404.
    [Test]
    public async Task Delete_Marks_Book_Deleted_And_Get_Returns_404()
    {
        var created = await CreateAsync(NewBook());

        var delete = await _client.DeleteAsync($"/api/books/{created.Id}");
        Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var stored = await _books.Find(b => b.Id == created.Id).FirstAsync();
        Assert.That(stored.IsDeleted, Is.True);

        var get = await _client.GetAsync($"/api/books/{created.Id}");
        Assert.That(get.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // 5. O carte invalidă (fără titlu, an 0) e respinsă cu 400 și nu ajunge în bază.
    [Test]
    public async Task Invalid_Book_Returns_400_And_Is_Not_Saved()
    {
        var before = await _books.CountDocumentsAsync(FilterDefinition<Book>.Empty);

        var response = await _client.PostAsJsonAsync("/api/books",
            new { title = "", author = "Cineva", publishedYear = 0 });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var after = await _books.CountDocumentsAsync(FilterDefinition<Book>.Empty);
        Assert.That(after, Is.EqualTo(before));
    }
}
