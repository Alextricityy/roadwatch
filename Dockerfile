# The API with the built web app in its wwwroot: one container, one origin (see CLAUDE.md, "Web app").
# Build from the repo root: docker build -t roadwatch .
# Needs PostgreSQL + PostGIS + pgRouting (pgrouting/pgrouting:17-3.5-3.8.0) at ConnectionStrings__roadwatch; add
# "GSS Encryption Mode=Disable" to it (the image has no Kerberos library). The API applies migrations on start.
# The importer is published into /importer and run with docker exec (monthly, from the VPS's crontab: ADR 0009).
# compose.yaml runs this image with the database. More in the README ("In a container" and "Deploying").

FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Roadwatch.Core/Roadwatch.Core.csproj src/Roadwatch.Core/
COPY src/Roadwatch.Data/Roadwatch.Data.csproj src/Roadwatch.Data/
COPY src/Roadwatch.ServiceDefaults/Roadwatch.ServiceDefaults.csproj src/Roadwatch.ServiceDefaults/
COPY src/Roadwatch.Api/Roadwatch.Api.csproj src/Roadwatch.Api/
COPY src/Roadwatch.Importer/Roadwatch.Importer.csproj src/Roadwatch.Importer/
RUN dotnet restore src/Roadwatch.Api/Roadwatch.Api.csproj && dotnet restore src/Roadwatch.Importer/Roadwatch.Importer.csproj
COPY src/ src/
RUN dotnet publish src/Roadwatch.Api/Roadwatch.Api.csproj -c Release --no-restore -o /app \
 && dotnet publish src/Roadwatch.Importer/Roadwatch.Importer.csproj -c Release --no-restore -o /importer

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# curl for Coolify's health check (GET /health on 8080); the base image has neither curl nor wget.
RUN apt-get update \
 && apt-get install -y --no-install-recommends curl \
 && rm -rf /var/lib/apt/lists/*
# The importer's download cache (compose mounts a volume here), writable by the app user.
RUN mkdir -p /data/cache && chown $APP_UID /data/cache
WORKDIR /app
COPY --from=api /importer /importer
COPY --from=api /app ./
COPY --from=web /web/dist ./wwwroot
# Coolify's Traefik is the only way in, so trust the one X-Forwarded-For hop it adds (Program.cs).
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ForwardedHeaders__Enabled=true
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 CMD curl -fsS http://localhost:8080/health || exit 1
USER $APP_UID
ENTRYPOINT ["dotnet", "Roadwatch.Api.dll"]
