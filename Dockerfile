# Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/RequestGuard.Core/RequestGuard.Core.csproj src/RequestGuard.Core/
COPY src/RequestGuard.Api/RequestGuard.Api.csproj src/RequestGuard.Api/
RUN dotnet restore src/RequestGuard.Api
COPY src/RequestGuard.Core src/RequestGuard.Core
COPY src/RequestGuard.Api src/RequestGuard.Api
RUN dotnet publish src/RequestGuard.Api -c Release -o /app --no-restore

# Run. The trained model is part of the published output, so no data or training is needed here.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV PORT=8080
EXPOSE 8080
# Hosts such as Render tell the container which port to listen on through PORT.
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT} exec dotnet RequestGuard.Api.dll"]
