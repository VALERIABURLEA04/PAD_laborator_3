using System.ComponentModel;
using ModelContextProtocol.Server;

namespace BookCatalog.McpServer;

// Tool-uri pentru endpoint-urile /gateway/* ale Smart Proxy-ului: starea instanțelor, balansare,
// circuit breaker, cache, statistici, test de încărcare și containere.
// Acțiunile care schimbă starea cer tokenul de administrare (variabila BOOKCATALOG_ADMIN_TOKEN).
[McpServerToolType]
public static class GatewayTools
{
    [McpServerTool(Name = "gateway_pregatit"),
     Description("Verifică prin GET /gateway/ready dacă gateway-ul poate servi cereri: Discovery răspunde și există cel puțin o instanță API sănătoasă. Folosește înainte de alte operații sau când utilizatorul întreabă dacă aplicația merge.")]
    public static Task<string> GatewayPregatit(
        BookCatalogClient client, CancellationToken cancellationToken = default)
        => client.GetAsync("gateway/ready", cancellationToken);

    [McpServerTool(Name = "instante_api"),
     Description("Listează instanțele API cunoscute de gateway (GET /gateway/backends): health check, heartbeat din Discovery, starea circuitului (CLOSED/OPEN/HALF-OPEN), cereri, eșecuri și latență. Folosește pentru întrebări ca „care API-uri sunt căzute?” sau „ce instanțe rulează?”.")]
    public static Task<string> InstanteApi(
        BookCatalogClient client, CancellationToken cancellationToken = default)
        => client.GetAsync("gateway/backends", cancellationToken);

    [McpServerTool(Name = "schimba_balansarea"),
     Description("Schimbă modul de load balancing al gateway-ului (PUT /gateway/balancing): „RoundRobin” împarte cererile pe rând la toate instanțele, „Sticky” trimite același client mereu la aceeași instanță. Acțiune administrativă.")]
    public static Task<string> SchimbaBalansarea(
        BookCatalogClient client,
        [Description("Modul dorit: RoundRobin sau Sticky.")] string mod,
        CancellationToken cancellationToken = default)
    {
        var normalized = mod?.Trim().ToLowerInvariant() switch
        {
            "roundrobin" or "round-robin" or "round robin" => "RoundRobin",
            "sticky" => "Sticky",
            _ => throw new ArgumentException("Mode must be RoundRobin or Sticky.", nameof(mod))
        };
        return client.PutAsync("gateway/balancing", new { mode = normalized }, cancellationToken);
    }

    [McpServerTool(Name = "reseteaza_circuit"),
     Description("Închide forțat circuit breaker-ul unei instanțe API (PUT /gateway/backends/{id}/circuit), ca să primească din nou cereri imediat. Acțiune administrativă.")]
    public static Task<string> ReseteazaCircuit(
        BookCatalogClient client,
        [Description("ID-ul instanței, de exemplu api1, api2 sau api3.")] string instanta,
        CancellationToken cancellationToken = default)
        => client.PutAsync($"gateway/backends/{ValidInstance(instanta)}/circuit", new { }, cancellationToken);

    [McpServerTool(Name = "simuleaza_eroare"),
     Description("Pornește sau oprește eroarea simulată pe o instanță API (PUT /gateway/backends/{id}/fault). Cu eroarea pornită, instanța răspunde 503 la /api/books, dar /health rămâne verde, iar circuit breaker-ul gateway-ului o scoate din rotație după 3 eșecuri. Folosește doar la cererea explicită de a demonstra circuit breaker-ul.")]
    public static Task<string> SimuleazaEroare(
        BookCatalogClient client,
        [Description("ID-ul instanței, de exemplu api2.")] string instanta,
        [Description("true pornește eroarea, false o oprește.")] bool pornita,
        CancellationToken cancellationToken = default)
        => client.PutAsync($"gateway/backends/{ValidInstance(instanta)}/fault", new { enabled = pornita }, cancellationToken);

    [McpServerTool(Name = "goleste_cache"),
     Description("Golește cache-ul Redis al gateway-ului (DELETE /gateway/cache). După asta, următoarele GET-uri ajung din nou la API-uri (X-Cache: MISS). Acțiune administrativă.")]
    public static Task<string> GolesteCache(
        BookCatalogClient client, CancellationToken cancellationToken = default)
        => client.DeleteAsync("gateway/cache", cancellationToken);

    [McpServerTool(Name = "reseteaza_statistici"),
     Description("Resetează metricile gateway-ului: latențe P50/P95/P99, contoarele de cache și ale cozii cu priorități (DELETE /gateway/statistics). Nu șterge date. Acțiune administrativă.")]
    public static Task<string> ReseteazaStatistici(
        BookCatalogClient client, CancellationToken cancellationToken = default)
        => client.DeleteAsync("gateway/statistics", cancellationToken);

    [McpServerTool(Name = "test_incarcare"),
     Description("Rulează un test de încărcare din gateway (POST /gateway/load-tests): trimite simultan N cereri cu priorități amestecate și întoarce timpii medii pe HIGH/NORMAL/LOW. Arată că HIGH așteaptă cel mai puțin în coada cu priorități. Acțiune administrativă.")]
    public static Task<string> TestIncarcare(
        BookCatalogClient client,
        [Description("Numărul total de cereri, între 10 și 500.")] int total = 120,
        [Description("Procentul de cereri HIGH.")] int procentHigh = 20,
        [Description("Procentul de cereri LOW; restul sunt NORMAL.")] int procentLow = 50,
        [Description("true ocolește cache-ul, ca cererile să ajungă la API-uri.")] bool faraCache = true,
        CancellationToken cancellationToken = default)
    {
        if (total is < 10 or > 500) throw new ArgumentOutOfRangeException(nameof(total), "Total must be 10-500.");
        if (procentHigh < 0 || procentLow < 0 || procentHigh + procentLow > 100)
            throw new ArgumentException("Percentages must be non-negative and add up to at most 100.");
        return client.PostAsync("gateway/load-tests",
            new { total, highPercent = procentHigh, lowPercent = procentLow, path = "/api/books", bypassCache = faraCache },
            cancellationToken);
    }

    [McpServerTool(Name = "containere"),
     Description("Listează containerele aplicației și starea lor (GET /gateway/containers). Funcționează local cu Docker Compose sau Kubernetes; în AWS ECS lista e goală, deoarece serviciile se administrează din consola ECS.")]
    public static Task<string> Containere(
        BookCatalogClient client, CancellationToken cancellationToken = default)
        => client.GetAsync("gateway/containers", cancellationToken);

    [McpServerTool(Name = "schimba_stare_container"),
     Description("Oprește („stopped”, ca un Kill) sau pornește („running”) un container al aplicației (PUT /gateway/containers/{service}/state), pentru demonstrații de failover. Doar local (Docker Compose / Kubernetes). Acțiune distructivă: folosește numai la cererea explicită a utilizatorului.")]
    public static Task<string> SchimbaStareContainer(
        BookCatalogClient client,
        [Description("Numele serviciului, de exemplu api2, mongo1a sau redis.")] string serviciu,
        [Description("Starea dorită: stopped sau running.")] string stare,
        CancellationToken cancellationToken = default)
    {
        var state = stare?.Trim().ToLowerInvariant();
        if (state is not ("stopped" or "running"))
            throw new ArgumentException("State must be stopped or running.", nameof(stare));
        return client.PutAsync($"gateway/containers/{ValidInstance(serviciu)}/state", new { state }, cancellationToken);
    }

    private static string ValidInstance(string value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !System.Text.RegularExpressions.Regex.IsMatch(value, "^[A-Za-z0-9_.-]{1,64}$"))
            throw new ArgumentException("Instance or service name contains invalid characters.", nameof(value));
        return Uri.EscapeDataString(value.Trim());
    }
}
