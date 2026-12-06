# syntax=docker/dockerfile:1.7
# BlueAdmin production image: React build + .NET publish, runs as non-root on :8080 behind Caddy.
# Build: GITHUB_PACKAGES_TOKEN=... docker build --secret id=github_packages_token,env=GITHUB_PACKAGES_TOKEN -t blueadmin/api .

FROM node:22-alpine AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN mkdir -p ../src/BlueAdmin.Api && npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/BlueAdmin.Domain/BlueAdmin.Domain.csproj src/BlueAdmin.Domain/
COPY src/BlueAdmin.Application/BlueAdmin.Application.csproj src/BlueAdmin.Application/
COPY src/BlueAdmin.Infrastructure/BlueAdmin.Infrastructure.csproj src/BlueAdmin.Infrastructure/
COPY src/BlueAdmin.Api/BlueAdmin.Api.csproj src/BlueAdmin.Api/
# The read:packages token is a build secret: it never lands in a layer or in the image.
RUN --mount=type=secret,id=github_packages_token,required=true \
    GITHUB_PACKAGES_TOKEN="$(cat /run/secrets/github_packages_token)" dotnet restore src/BlueAdmin.Api/BlueAdmin.Api.csproj
COPY src/ src/
# Server-written emails read the same translations as the web (embedded resources).
COPY web/src/i18n/ web/src/i18n/
RUN dotnet publish src/BlueAdmin.Api/BlueAdmin.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=1
# Npgsql loads GSSAPI at start-up; without the library it logs an error on every start.
RUN apt-get update && apt-get install -y --no-install-recommends libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*
COPY --from=build /app ./
COPY --from=web /src/src/BlueAdmin.Api/wwwroot ./wwwroot
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "BlueAdmin.Api.dll"]
