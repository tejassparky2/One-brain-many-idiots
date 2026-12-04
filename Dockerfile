# Browser edition server: serves the client (wwwroot) and the game WebSocket on one port.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Packages/com.onebrain.core/Runtime Packages/com.onebrain.core/Runtime
COPY dotnet/OneBrain.Core dotnet/OneBrain.Core
COPY dotnet/OneBrain.Game dotnet/OneBrain.Game
COPY dotnet/OneBrain.Server dotnet/OneBrain.Server
RUN dotnet publish dotnet/OneBrain.Server/OneBrain.Server.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV PORT=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "OneBrain.Server.dll"]
