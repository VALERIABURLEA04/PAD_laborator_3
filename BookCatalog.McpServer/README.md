# BookCatalog MCP server

Server MCP local (transport STDIO), construit cu SDK-ul oficial C# `ModelContextProtocol` 2.x.
Agentul AI (de exemplu Claude Desktop) pornește serverul pe calculatorul local. Fiecare tool
trimite o cerere HTTP la Gateway-ul BookCatalog, iar gateway-ul o duce la API-uri și la baza de date:

```
Agent (Claude Desktop) ──STDIO──► BookCatalog.McpServer ──HTTP──► Gateway (cloud sau local) ──► API ──► MongoDB
```

Serverul nu se conectează direct la MongoDB: folosește doar endpoint-urile publice ale gateway-ului.

## Tool-uri

| Tool | Endpoint | Ce face |
|---|---|---|
| `lista_carti` | `GET /api/books` | Lista cărților, paginată |
| `cauta_carti_dupa_autor` | `GET /api/books` + filtru | Cărțile unui autor (de exemplu Ernest Hemingway) |
| `cauta_carti_dupa_titlu` | `GET /api/books` + filtru | Cărți după o parte din titlu |
| `cauta_carti_dupa_an` | `GET /api/books` + filtru | Cărți publicate într-un interval de ani |
| `detalii_carte` | `GET /api/books/{id}` | O carte după ID |
| `adauga_carte` | `POST /api/books` | Adaugă o carte |
| `modifica_carte` | `PUT /api/books/{id}` | Modifică o carte |
| `sterge_carte` | `DELETE /api/books/{id}` | Șterge o carte |
| `stare_gateway` | `GET /gateway/health` | Gateway-ul răspunde? |
| `gateway_pregatit` | `GET /gateway/ready` | Există instanțe API sănătoase? |
| `statistici_gateway` | `GET /gateway/stats` | Tot ce arată dashboard-ul |
| `instante_api` | `GET /gateway/backends` | Instanțele API: health, heartbeat, circuit |
| `stare_baze_date` | `GET /gateway/databases` | Bazele de date: număr de cărți, sincronizare |
| `schimba_balansarea` | `PUT /gateway/balancing` | RoundRobin / Sticky |
| `reseteaza_circuit` | `PUT /gateway/backends/{id}/circuit` | Închide circuitul unei instanțe |
| `simuleaza_eroare` | `PUT /gateway/backends/{id}/fault` | Pornește/oprește eroarea simulată |
| `goleste_cache` | `DELETE /gateway/cache` | Golește cache-ul Redis |
| `reseteaza_statistici` | `DELETE /gateway/statistics` | Resetează metricile |
| `test_incarcare` | `POST /gateway/load-tests` | Test de încărcare cu priorități |
| `containere` | `GET /gateway/containers` | Containerele (doar local) |
| `schimba_stare_container` | `PUT /gateway/containers/{service}/state` | Kill / Start container (doar local) |

Descrierile tool-urilor spun agentului când să le folosească. Tool-urile care modifică date sau starea
sistemului sunt marcate ca atare, ca agentul să le apeleze doar la cererea explicită a utilizatorului.

## Configurare

| Variabilă de mediu | Implicit | Rol |
|---|---|---|
| `BOOKCATALOG_GATEWAY_URL` | ALB-ul din AWS | Adresa gateway-ului. Local: `http://localhost:8080` |
| `BOOKCATALOG_ADMIN_TOKEN` | — | Tokenul pentru acțiunile administrative (`X-Admin-Token`). Doar în cloud |

## Conectarea la Claude Desktop

Aplicația desktop e necesară: serverul rulează local, prin STDIO, deci varianta web nu îl poate porni.

### Varianta A: prin Docker (nu trebuie instalat .NET)

1. Construiește imaginea, din rădăcina repository-ului:

   ```powershell
   docker build -f BookCatalog.McpServer/Dockerfile -t bookcatalog-mcp .
   ```

2. Claude Desktop → **Settings → Developer → Edit Config**. În `claude_desktop_config.json` adaugă:

   ```json
   {
     "mcpServers": {
       "bookcatalog": {
         "command": "docker",
         "args": ["run", "-i", "--rm",
                  "-e", "BOOKCATALOG_GATEWAY_URL",
                  "-e", "BOOKCATALOG_ADMIN_TOKEN",
                  "bookcatalog-mcp"],
         "env": {
           "BOOKCATALOG_GATEWAY_URL": "http://bookcatalog-alb-1196534455.eu-north-1.elb.amazonaws.com",
           "BOOKCATALOG_ADMIN_TOKEN": ""
         }
       }
     }
   }
   ```

   Pentru aplicația care rulează local cu Docker Compose, folosește
   `"BOOKCATALOG_GATEWAY_URL": "http://host.docker.internal:8080"`.

### Varianta B: cu .NET SDK 10 instalat

```powershell
dotnet build BookCatalog.McpServer/BookCatalog.McpServer.csproj -c Release
```

```json
{
  "mcpServers": {
    "bookcatalog": {
      "command": "C:\\Program Files\\dotnet\\dotnet.exe",
      "args": ["D:\\UTM 2026-2027\\PAD\\PAD_laborator_3\\BookCatalog.McpServer\\bin\\Release\\net10.0\\BookCatalog.McpServer.dll"],
      "env": { "BOOKCATALOG_GATEWAY_URL": "http://localhost:8080" }
    }
  }
}
```

Folosește căile complete de pe calculatorul tău. Nu porni serverul cu `dotnet run`: mesajele de build
ajung pe stdout și strică protocolul MCP. Serverul scrie logurile pe stderr.

### Verificare

1. Închide complet Claude Desktop (și din tray) și pornește-l din nou.
2. Într-o conversație nouă: **+ → Connectors**. `bookcatalog` trebuie să apară activ, cu tool-urile de mai sus.
3. Dacă nu apare sau e marcat cu eroare: **Settings → Developer** arată starea serverului și logul lui.
   Cauze frecvente: calea greșită spre `dotnet.exe` / DLL, Docker Desktop oprit, imaginea neconstruită.

Exemple de cereri:

- „Ce cărți de Ernest Hemingway avem în catalog?”
- „Care instanțe API sunt sănătoase acum?”
- „Adaugă cartea «Fiesta» de Ernest Hemingway, publicată în 1926.”
- „Pune gateway-ul pe Sticky și spune-mi ce instanță primește cererile.”
- „Rulează un test de încărcare cu 100 de cereri și compară timpii HIGH și LOW.”
