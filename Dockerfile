# Packaged server: builds the web UI and serves it from the same origin as the API.
FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ ./src/
RUN dotnet publish src/NexusWatch.Server/NexusWatch.Server.csproj -c Release -o /out --nologo

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# ping is required for unprivileged ICMP checks; libgssapi avoids a runtime warning from the PostgreSQL driver.
RUN apt-get update && apt-get install -y --no-install-recommends iputils-ping libgssapi-krb5-2 curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out ./
COPY --from=web /web/dist ./wwwroot
RUN mkdir -p /var/lib/nexuswatch/keys && chown -R app:app /var/lib/nexuswatch
USER app
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --start-period=40s CMD curl -fsS http://localhost:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "NexusWatch.Server.dll"]
