# syntax=docker/dockerfile:1

# ---------------------------------------------------------------------------
# Build stage
# ---------------------------------------------------------------------------
# The build runs on the builder's own platform: the published app is portable (no native host), so the arm64 image needs no emulation here.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG Channel=local
ARG BuildNumber=0
ARG BuildDate=
WORKDIR /src

# Restore first (better layer caching).
COPY ["global.json", "Directory.Build.props", "./"]
COPY ["lib/MatUi/MatUi.csproj", "lib/MatUi/"]
COPY ["src/MatBi.Core/MatBi.Core.csproj", "src/MatBi.Core/"]
COPY ["src/MatBi.Infrastructure/MatBi.Infrastructure.csproj", "src/MatBi.Infrastructure/"]
COPY ["src/MatBi.Web/MatBi.Web.csproj", "src/MatBi.Web/"]
RUN dotnet restore "src/MatBi.Web/MatBi.Web.csproj"

COPY lib lib
COPY src src
# Fall back to today's date when BuildDate is not supplied, so the version never ends in "-".
RUN BUILD_DATE="${BuildDate:-$(date -u +%Y%m%d)}" && \
    dotnet publish "src/MatBi.Web/MatBi.Web.csproj" \
    -c Release -o /app/publish --no-restore \
    -p:UseAppHost=false \
    -p:Channel=$Channel -p:BuildNumber=$BuildNumber -p:BuildDate=$BUILD_DATE

# ---------------------------------------------------------------------------
# Runtime stage (ASP.NET Core base image)
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

LABEL org.opencontainers.image.title="MatBi" \
      org.opencontainers.image.description="Daten auswerten und als Dashboard teilen, auf dem eigenen Server" \
      org.opencontainers.image.source="https://github.com/Real-TTX/MatBi"

WORKDIR /app

# ASPNETCORE_HTTP_PORTS is also where the health check looks.
ENV ASPNETCORE_HTTP_PORTS=2442 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0 \
    DataDirectory=/data \
    TimeZone=Europe/Berlin

EXPOSE 2442

COPY --from=build /app/publish .

# One volume for what the app keeps in files: the keys that protect the forms and the stored secrets, later also uploaded files.
# The database is the other container.
RUN mkdir -p /data/keys && chown -R $APP_UID:$APP_UID /data
VOLUME /data
USER $APP_UID

# The app checks itself on /api/health, so the image needs no curl.
HEALTHCHECK --interval=30s --timeout=8s --start-period=30s --retries=3 \
    CMD ["dotnet", "MatBi.Web.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "MatBi.Web.dll"]
