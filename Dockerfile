# syntax=docker/dockerfile:1

# The pages: exactly the locked package versions. Both build stages run on the builder's own platform also for an
# arm64 image, because their output is the same for every architecture.
FROM --platform=$BUILDPLATFORM node:26-alpine AS client
WORKDIR /src/client
COPY client/package.json client/package-lock.json ./
RUN npm ci --no-fund --no-audit
COPY client/ ./
RUN npm run build

# The server. The SDK is the exact version in global.json, because the locked package versions follow it.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src
COPY .editorconfig global.json Directory.Build.props Directory.Packages.props VERSION ./
COPY src/SecurityAudit/SecurityAudit.csproj src/SecurityAudit/packages.lock.json src/SecurityAudit/
RUN dotnet restore src/SecurityAudit/SecurityAudit.csproj --locked-mode
COPY examples/imports/ examples/imports/
COPY src/ src/
COPY --from=client /src/src/SecurityAudit/wwwroot/ src/SecurityAudit/wwwroot/
RUN dotnet publish src/SecurityAudit/SecurityAudit.csproj -c Release --no-restore -o /app -p:UseAppHost=false \
    && mkdir -p /data

# A chiseled image: no shell and no package manager, and a user without root rights. The "extra" variant has the
# language and time zone data that the Finnish formats and the local day need.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
COPY --from=build --chown=1654:1654 /data /data
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0 \
    DATA_PATH=/data
USER 1654
VOLUME /data
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD ["dotnet", "/app/SecurityAudit.dll", "--health-check"]
ENTRYPOINT ["dotnet", "SecurityAudit.dll"]
