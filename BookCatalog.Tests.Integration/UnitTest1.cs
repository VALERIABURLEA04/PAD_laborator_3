using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NUnit.Framework;

namespace BookCatalog.Tests.Integration;

public class BooksCloudTests
{
    private static readonly HttpClient Client = new()
    {
        BaseAddress = new Uri("http://bookcatalog-alb-1196534455.eu-north-1.elb.amazonaws.com"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    // Creează o carte de test și returnează id-ul ei
    private static async Task<string> CreateTestBook()
    {
        var book = new
        {
            title = "Carte de test",
            author = "Autor Test",
            publishedYear = 2020,
            description = "creata de teste",
            tags = new[] { "test" }
        };

        var response = await Client.PostAsJsonAsync("/api/books", book);
        Assert.That(response.IsSuccessStatusCode, Is.True,
            $"POST /api/books a eșuat: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
                return prop.Value.ToString();
        }
        throw new Exception("Răspunsul nu conține câmpul id");
    }

    // Reîncearcă GET până primește statusul dorit (API-urile se sincronizează la ~1s)
    private static async Task<HttpStatusCode> GetUntil(string url, HttpStatusCode expected)
    {
        HttpStatusCode last = default;
        for (var i = 0; i < 15; i++)
        {
            var response = await Client.GetAsync(url);
            last = response.StatusCode;
            if (last == expected) return last;
            await Task.Delay(500);
        }
        return last;
    }

    // Reîncearcă DELETE până reușește (cartea trebuie să se sincronizeze pe toate API-urile)
    private static async Task<HttpResponseMessage> DeleteUntilSuccess(string url)
    {
        HttpResponseMessage response = null!;
        for (var i = 0; i < 15; i++)
        {
            response = await Client.DeleteAsync(url);
            if (response.IsSuccessStatusCode) return response;
            await Task.Delay(500);
        }
        return response;
    }

    // 1
    [Test]
    public async Task Get_Books_Returns_200()
    {
        var response = await Client.GetAsync("/api/books");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // 2 - id valid ca format (ObjectId), dar care nu există
    [Test]
    public async Task Get_Inexistent_Book_Returns_404()
    {
        var response = await Client.GetAsync("/api/books/000000000000000000000000");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // 3
    [Test]
    public async Task Accept_Xml_Returns_Xml()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/books");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xml"));
        var response = await Client.SendAsync(req);

        Assert.That(response.Content.Headers.ContentType?.MediaType, Does.Contain("xml"));
    }

    // 4
    [Test]
    public async Task Post_Then_Get_Returns_Created_Book()
    {
        var id = await CreateTestBook();

        var status = await GetUntil($"/api/books/{id}", HttpStatusCode.OK);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));

        await DeleteUntilSuccess($"/api/books/{id}"); // curățenie
    }

    // 5
    [Test]
    public async Task Delete_Then_Get_Returns_404()
    {
        var id = await CreateTestBook();

        var delete = await DeleteUntilSuccess($"/api/books/{id}");
        Assert.That(delete.IsSuccessStatusCode, Is.True,
            $"DELETE a eșuat: {(int)delete.StatusCode}");

        var status = await GetUntil($"/api/books/{id}", HttpStatusCode.NotFound);
        Assert.That(status, Is.EqualTo(HttpStatusCode.NotFound));
    }
}