# syntax=docker/dockerfile:1.7
# SDK 8.0.314 has no tag in the current official MCR tag inventory.
# Use the official SDK archive, verified against Microsoft's release metadata.
FROM mcr.microsoft.com/dotnet/aspnet:8.0.33-bookworm-slim@sha256:b14a41431d252c640aae69b52320e512050fc53bafcb5012b97ccb9ca173c2d5 AS sdk
USER root
# Prepared by prepare-sdk.ps1 (public Microsoft artifact, excluded from Git).
# Avoid daemon remote-ADD truncation; both host and build verify the same hash.
COPY deploy/docker/sdk-cache/dotnet-sdk-8.0.314-linux-x64.tar.gz /tmp/sdk.tar.gz
RUN echo 'afbb0d70392e792c0b58b9f64d7dd6f945760c79bb3995d3bc5998c6d10f38794e56ce634d5207464301c0b0db60a96d3df6f83b68b6c8d66d7a76e466b4b120  /tmp/sdk.tar.gz' | sha512sum -c - \
    && mkdir /opt/sdk \
    && tar -xzf /tmp/sdk.tar.gz -C /opt/sdk \
    && rm /tmp/sdk.tar.gz
ENV DOTNET_ROOT=/opt/sdk PATH=/opt/sdk:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /source
COPY global.json Directory.Build.props ./
COPY src/ ./src/
RUN test "$(dotnet --version)" = '8.0.314'

FROM sdk AS api-publish
RUN --mount=type=cache,id=propflow-nuget,target=/root/.nuget/packages \
    dotnet restore src/PropFlow.Api/PropFlow.Api.csproj \
    && dotnet publish src/PropFlow.Api/PropFlow.Api.csproj -c Release --no-restore --self-contained false -o /publish /p:UseAppHost=false

FROM sdk AS web-publish
RUN --mount=type=cache,id=propflow-nuget,target=/root/.nuget/packages \
    dotnet restore src/PropFlow.Web/PropFlow.Web.csproj \
    && dotnet publish src/PropFlow.Web/PropFlow.Web.csproj -c Release --no-restore -o /publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0.33-bookworm-slim@sha256:b14a41431d252c640aae69b52320e512050fc53bafcb5012b97ccb9ca173c2d5 AS runtime
WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_HTTP_PORTS=8080
RUN mkdir /keys && chown 1654:1654 /keys
COPY --chmod=0555 deploy/docker/http-health.sh /usr/local/bin/http-health
USER 1654:1654
EXPOSE 8080

FROM runtime AS api
COPY --from=api-publish --chown=1654:1654 /publish/ ./
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 CMD ["/usr/local/bin/http-health", "/api/v1/auth/me", "401"]
ENTRYPOINT ["dotnet", "PropFlow.Api.dll"]

FROM runtime AS web
COPY --from=web-publish --chown=1654:1654 /publish/ ./
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 CMD ["/usr/local/bin/http-health", "/login", "200"]
ENTRYPOINT ["dotnet", "PropFlow.Web.dll"]

# CI-only target. The bundle is generated and rehearsed before image build.
# It contains schema SQL and deployment tooling, never secrets or database data.
FROM api AS api-release
COPY --chown=1654:1654 deploy/docker/release-bundle/ /release/
