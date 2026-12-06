# The API with the built web app in its wwwroot: one container, one origin (see CLAUDE.md, "Web app").
# Build from the repo root: docker build -t roadwatch .
# Needs PostgreSQL + PostGIS + pgRouting (pgrouting/pgrouting:17-3.5-3.8.0) at ConnectionStrings__roadwatch; add
# "GSS Encryption Mode=Disable" to it (the image has no Kerberos library). The API applies migrations on start.
# The importer is a separate step, not in this image. More in the README ("In a container").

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
RUN dotnet restore src/Roadwatch.Api/Roadwatch.Api.csproj
COPY src/ src/
RUN dotnet publish src/Roadwatch.Api/Roadwatch.Api.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /web/dist ./wwwroot
# Coolify's Traefik is the only way in, so trust the one X-Forwarded-For hop it adds (Program.cs).
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ForwardedHeaders__Enabled=true
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Roadwatch.Api.dll"]
