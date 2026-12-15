# Multi-stage build for WORKWEAVE ASP.NET Core 10 API (Apple Silicon ARM64 & AMD64 compatible)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY WorkWeave.API.csproj ./
RUN dotnet restore WorkWeave.API.csproj

COPY . ./
RUN dotnet publish WorkWeave.API.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Install curl for container health checks
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish ./

# Pre-create non-root attachment storage directory before volume mount initialization
RUN mkdir -p /app/storage/attachments \
    && chown -R $APP_UID:$APP_UID /app/storage

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

USER $APP_UID
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=\"http://0.0.0.0:${PORT:-8080}\" exec dotnet WorkWeave.API.dll"]
