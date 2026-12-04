
FROM node:24.21.0-bookworm-slim AS web-build
WORKDIR /workspace/src/Web
COPY src/Web/package.json src/Web/package-lock.json ./
RUN npm ci --ignore-scripts
COPY src/Web/ ./
COPY assets/plates/salon-background-neutral-*.webp /workspace/assets/plates/
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0.401 AS server-build
WORKDIR /workspace
COPY global.json Directory.Build.props ./
COPY src/Server/Server.csproj src/Server/packages.lock.json src/Server/
RUN dotnet restore src/Server/Server.csproj --locked-mode
COPY src/Server/ src/Server/
COPY --from=web-build /workspace/src/Server/wwwroot/ src/Server/wwwroot/
ARG SOURCE_COMMIT
RUN dotnet publish src/Server/Server.csproj --no-restore -c Release -o /out -p:SourceRevisionId="$SOURCE_COMMIT"

FROM mcr.microsoft.com/dotnet/aspnet:10.0.12 AS runtime
WORKDIR /app

# Coolify healthcheck icin curl kurulumu
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=server-build /out ./
COPY docs/identity-email-licenses.txt /app/identity-email-licenses.txt
COPY docs/navigation-licenses.txt /app/navigation-licenses.txt
COPY src/Web/src/assets/fonts/Unna-OFL.txt /app/Unna-OFL.txt

RUN mkdir /app/keys && chown $APP_UID:$APP_UID /app/keys

ARG SOURCE_COMMIT
LABEL org.opencontainers.image.revision=${SOURCE_COMMIT}
RUN printf '%s' "$SOURCE_COMMIT" > /app/release-revision

ENV ASPNETCORE_HTTP_PORTS=8080

USER $APP_UID
EXPOSE 8080

ENTRYPOINT ["dotnet", "Server.dll"]
