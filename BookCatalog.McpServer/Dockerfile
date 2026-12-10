FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["BookCatalog.McpServer/BookCatalog.McpServer.csproj", "BookCatalog.McpServer/"]
RUN dotnet restore "BookCatalog.McpServer/BookCatalog.McpServer.csproj"
COPY BookCatalog.McpServer/ BookCatalog.McpServer/
RUN dotnet publish "BookCatalog.McpServer/BookCatalog.McpServer.csproj" -c Release -o /app /p:UseAppHost=false

# Serverul comunică prin STDIN/STDOUT (transport STDIO): containerul se pornește cu `docker run -i`.
FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "BookCatalog.McpServer.dll"]
