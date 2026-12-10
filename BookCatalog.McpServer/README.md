# BookCatalog MCP server

Server MCP local (STDIO) pentru Codex/Claude. Tool-urile apelează Gateway-ul din AWS,
care apoi trimite cererile la API-urile ECS și MongoDB Atlas. Nu se conectează direct
la MongoDB și nu folosește Zapier.

## Pornire

Necesită .NET SDK 10. Din rădăcina repository-ului:

```powershell
dotnet build BookCatalog.McpServer/BookCatalog.McpServer.csproj
```

În Codex Desktop: **Settings → MCP servers → Add server → STDIO**.

- Name: `bookcatalog`
- Command: calea completă spre `dotnet.exe` (de exemplu `C:\Users\user\.dotnet\dotnet.exe`)
- Arguments: calea completă spre
  `BookCatalog.McpServer\bin\Debug\net10.0\BookCatalog.McpServer.dll`

Nu folosi `dotnet run` ca launcher STDIO: mesajele de build pot ajunge pe stdout
și pot strica protocolul MCP. Serverul scrie logurile pe stderr.

Implicit, serverul folosește ALB-ul BookCatalog din `eu-north-1`. Dacă adresa se
schimbă, setează `BOOKCATALOG_GATEWAY_URL` în configurația serverului MCP.
Serviciile ECS trebuie să ruleze pentru ca tool-urile să primească date.

Exemple de întrebări:

- „Verifică dacă Gateway-ul BookCatalog rulează.”
- „Arată-mi primele 10 cărți din BookCatalog cloud.”
- „Ce cărți are autorul X?”

Tool-urile `adauga_carte`, `modifica_carte` și `sterge_carte` schimbă date
reale în cloud. Gateway-ul actual expune API-ul cărților prin HTTP fără
autentificare; înainte de a publica un server MCP accesibil altor utilizatori,
adaugă HTTPS și protejează operațiile de scriere la nivelul API-ului.
