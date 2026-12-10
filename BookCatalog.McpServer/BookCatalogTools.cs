using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;

namespace BookCatalog.McpServer;

[McpServerToolType]
public static class BookCatalogTools
{
    [McpServerTool(Name = "lista_carti"),
     Description("Citește cărțile reale din BookCatalog prin Gateway-ul AWS. Folosește pentru întrebări despre catalog; răspunsul este paginat și conține numărul total de cărți.")]
    public static async Task<string> ListaCarti(
        BookCatalogClient client,
        [Description("Poziția primei cărți, de la 0.")] int offset = 0,
        [Description("Numărul de cărți de întors, între 1 și 100.")] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0 || limit is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(limit), "offset must be >= 0 and limit must be 1-100.");

        var books = await client.GetBooksAsync(cancellationToken);
        return JsonSerializer.Serialize(new
        {
            total = books.Count,
            offset,
            limit,
            books = books.Skip(offset).Take(limit)
        });
    }

    [McpServerTool(Name = "cauta_carti_dupa_autor"),
     Description("Găsește în baza de date din cloud toate cărțile al căror nume de autor conține textul dat, fără diferență între litere mari și mici. Folosește când utilizatorul întreabă ce a scris un autor.")]
    public static async Task<string> CautaCartiDupaAutor(
        BookCatalogClient client,
        [Description("Numele autorului sau o parte din nume.")] string author,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(author))
            throw new ArgumentException("Author must not be empty.", nameof(author));

        var books = await client.GetBooksAsync(cancellationToken);
        var matches = books.Where(book =>
            book.Author.Contains(author.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return JsonSerializer.Serialize(new { author, total = matches.Count, books = matches });
    }

    [McpServerTool(Name = "cauta_carti_dupa_an"),
     Description("Găsește cărțile din BookCatalog publicate într-un interval de ani (inclusiv capetele). Folosește pentru întrebări ca „cărți apărute după 2020” (deLa = 2021) sau „cărți din secolul XIX” (deLa = 1801, panaLa = 1900).")]
    public static async Task<string> CautaCartiDupaAn(
        BookCatalogClient client,
        [Description("Primul an inclus. Lipsă = fără limită inferioară.")] int? deLa = null,
        [Description("Ultimul an inclus. Lipsă = fără limită superioară.")] int? panaLa = null,
        CancellationToken cancellationToken = default)
    {
        var books = await client.GetBooksAsync(cancellationToken);
        var matches = books.Where(book =>
            (deLa is null || book.PublishedYear >= deLa) &&
            (panaLa is null || book.PublishedYear <= panaLa)).OrderBy(book => book.PublishedYear).ToList();
        return JsonSerializer.Serialize(new { deLa, panaLa, total = matches.Count, books = matches });
    }

    [McpServerTool(Name = "cauta_carti_dupa_titlu"),
     Description("Găsește cărțile din BookCatalog al căror titlu conține textul dat, fără diferență între litere mari și mici. Folosește când utilizatorul caută o carte după nume, dar nu știe ID-ul.")]
    public static async Task<string> CautaCartiDupaTitlu(
        BookCatalogClient client,
        [Description("Titlul sau o parte din titlu.")] string titlu,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(titlu))
            throw new ArgumentException("Title must not be empty.", nameof(titlu));

        var books = await client.GetBooksAsync(cancellationToken);
        var matches = books.Where(book =>
            book.Title.Contains(titlu.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return JsonSerializer.Serialize(new { titlu, total = matches.Count, books = matches });
    }
    [McpServerTool(Name = "detalii_carte"),
     Description("Citește o carte din BookCatalog după ID-ul MongoDB, prin GET /api/books/{id}. Folosește când utilizatorul indică un ID exact.")]
    public static Task<string> DetaliiCarte(
        BookCatalogClient client,
        [Description("ID-ul MongoDB al cărții: 24 de caractere hexazecimale.")] string id,
        CancellationToken cancellationToken = default)
        => client.GetAsync($"api/books/{ValidId(id)}", cancellationToken);

    [McpServerTool(Name = "stare_gateway"),
     Description("Verifică dacă Gateway-ul BookCatalog din AWS răspunde la GET /gateway/health.")]
    public static Task<string> StareGateway(
        BookCatalogClient client, CancellationToken cancellationToken = default)
        => client.GetAsync("gateway/health", cancellationToken);

    [McpServerTool(Name = "statistici_gateway"),
     Description("Citește statisticile curente ale Gateway-ului din AWS: backend-uri, cache, balansare, coadă și latențe. Nu schimbă date.")]
    public static Task<string> StatisticiGateway(
        BookCatalogClient client, CancellationToken cancellationToken = default)
        => client.GetAsync("gateway/stats", cancellationToken);

    [McpServerTool(Name = "stare_baze_date"),
     Description("Citește prin Gateway starea celor trei baze de date BookCatalog și numărul de cărți din fiecare.")]
    public static Task<string> StareBazeDate(
        BookCatalogClient client, CancellationToken cancellationToken = default)
        => client.GetAsync("gateway/databases", cancellationToken);

    [McpServerTool(Name = "adauga_carte"),
     Description("Creează o carte nouă în baza de date BookCatalog din cloud prin POST /api/books. Modifică date reale; folosește numai la cererea explicită a utilizatorului.")]
    public static Task<string> AdaugaCarte(
        BookCatalogClient client,
        [Description("Titlul cărții.")] string title,
        [Description("Autorul cărții.")] string author,
        [Description("Anul publicării.")] int publishedYear,
        [Description("Descrierea opțională.")] string? description = null,
        [Description("Etichete opționale.")] string[]? tags = null,
        CancellationToken cancellationToken = default)
        => client.PostAsync("api/books",
            BookBody(title, author, publishedYear, description, tags), cancellationToken);

    [McpServerTool(Name = "modifica_carte"),
     Description("Înlocuiește o carte existentă din BookCatalog cloud prin PUT /api/books/{id}. Modifică date reale; folosește numai la cererea explicită a utilizatorului.")]
    public static Task<string> ModificaCarte(
        BookCatalogClient client,
        [Description("ID-ul MongoDB al cărții de modificat.")] string id,
        [Description("Noul titlu.")] string title,
        [Description("Noul autor.")] string author,
        [Description("Noul an al publicării.")] int publishedYear,
        [Description("Noua descriere opțională.")] string? description = null,
        [Description("Noile etichete opționale.")] string[]? tags = null,
        CancellationToken cancellationToken = default)
        => client.PutAsync($"api/books/{ValidId(id)}",
            BookBody(title, author, publishedYear, description, tags), cancellationToken);

    [McpServerTool(Name = "sterge_carte"),
     Description("Șterge o carte din BookCatalog cloud după ID prin DELETE /api/books/{id}. Acțiune distructivă; folosește numai dacă utilizatorul cere explicit ștergerea acelei cărți.")]
    public static Task<string> StergeCarte(
        BookCatalogClient client,
        [Description("ID-ul MongoDB al cărții de șters.")] string id,
        CancellationToken cancellationToken = default)
        => client.DeleteAsync($"api/books/{ValidId(id)}", cancellationToken);

    private static string ValidId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !Regex.IsMatch(id, "^[0-9a-fA-F]{24}$"))
            throw new ArgumentException("Book ID must contain exactly 24 hexadecimal characters.", nameof(id));
        return id;
    }

    private static object BookBody(string title, string author, int publishedYear,
        string? description, string[]? tags)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(author))
            throw new ArgumentException("Title and author are required.");
        if (publishedYear is < 1 or > 3000)
            throw new ArgumentOutOfRangeException(nameof(publishedYear), "Year must be between 1 and 3000.");
        return new
        {
            title = title.Trim(),
            author = author.Trim(),
            publishedYear,
            description,
            tags = tags ?? []
        };
    }
}
