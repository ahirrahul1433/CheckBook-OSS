# Stage 1: Flutter Web Build (pinned official Flutter 3.50.1 Stable / Dart 3.14.0)
FROM ubuntu:24.04 AS flutter-build

ENV DEBIAN_FRONTEND=noninteractive
ARG FLUTTER_VERSION=3.50.1
ARG FLUTTER_SHA256=4ad17fc8462fbcef2ba19ff4a78c0a16b7147fde1add8578e267ea62cdb92678
ARG FLUTTER_ARCHIVE=flutter_linux_${FLUTTER_VERSION}-stable.tar.xz
ARG FLUTTER_URL=https://storage.googleapis.com/flutter_infra_release/releases/stable/linux/${FLUTTER_ARCHIVE}

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        git \
        curl \
        ca-certificates \
        unzip \
        xz-utils \
        zip \
        libglu1-mesa \
    && rm -rf /var/lib/apt/lists/*

RUN curl -fsSL "${FLUTTER_URL}" -o "/tmp/${FLUTTER_ARCHIVE}" \
    && echo "${FLUTTER_SHA256}  /tmp/${FLUTTER_ARCHIVE}" | sha256sum -c - \
    && tar -xJf "/tmp/${FLUTTER_ARCHIVE}" -C /opt \
    && rm -f "/tmp/${FLUTTER_ARCHIVE}"

ENV PATH="/opt/flutter/bin:${PATH}"

RUN useradd -m -s /bin/bash flutter \
    && mkdir -p /src/frontend/checkbook \
    && chown -R flutter:flutter /opt/flutter /src

USER flutter

RUN FLUTTER_VER_OUT="$(flutter --version)" \
    && printf '%s\n' "${FLUTTER_VER_OUT}" \
    && printf '%s\n' "${FLUTTER_VER_OUT}" | grep -q "Flutter 3.50.1" \
    && DART_VER_OUT="$(dart --version 2>&1)" \
    && printf '%s\n' "${DART_VER_OUT}" \
    && printf '%s\n' "${DART_VER_OUT}" | grep -q "Dart SDK version: 3.14.0"

WORKDIR /src
COPY --chown=flutter:flutter frontend/checkbook/pubspec.yaml frontend/checkbook/pubspec.lock ./frontend/checkbook/
WORKDIR /src/frontend/checkbook
RUN flutter pub get

COPY --chown=flutter:flutter frontend/checkbook/ ./
RUN flutter build web --release

# Stage 2: .NET 10 LTS Build & Publish
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS dotnet-build
WORKDIR /src

COPY src/CheckBook.API/CheckBook.API.csproj src/CheckBook.API/
COPY src/CheckBook.Application/CheckBook.Application.csproj src/CheckBook.Application/
COPY src/CheckBook.Domain/CheckBook.Domain.csproj src/CheckBook.Domain/
COPY src/CheckBook.Infrastructure/CheckBook.Infrastructure.csproj src/CheckBook.Infrastructure/

RUN dotnet restore "src/CheckBook.API/CheckBook.API.csproj"

COPY src/ src/
RUN dotnet publish "src/CheckBook.API/CheckBook.API.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

# Stage 3: Production Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

RUN apt-get update \
    && apt-get install -y --no-install-recommends curl ca-certificates gnupg \
    && install -d /usr/share/postgresql-common/pgdg \
    && curl -fsSL https://www.postgresql.org/media/keys/ACCC4CF8.asc -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc \
    && . /etc/os-release \
    && echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt ${VERSION_CODENAME}-pgdg main" > /etc/apt/sources.list.d/pgdg.list \
    && apt-get update \
    && apt-get install -y --no-install-recommends postgresql-client-17 \
    && pg_dump --version \
    && pg_restore --version \
    && rm -rf /var/lib/apt/lists/*

COPY --from=dotnet-build /app/publish .
RUN mkdir -p /app/wwwroot /app/Backups /app/Uploads
COPY --from=flutter-build /src/frontend/checkbook/build/web/ /app/wwwroot/

RUN chown -R $APP_UID:$APP_UID /app
USER $APP_UID

ENV ASPNETCORE_ENVIRONMENT=Production
ENV PORT=10000
EXPOSE 10000

HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD sh -c 'curl -fsS "http://127.0.0.1:${PORT:-10000}/health/live" || exit 1'

ENTRYPOINT ["dotnet", "CheckBook.API.dll"]
