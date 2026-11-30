# Build from the backend folder:  docker build -f src/PingWatch.Worker/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /source
# Project files first, so the restore is cached until one of them changes.
COPY Directory.Build.props ./
COPY src/PingWatch.Domain/PingWatch.Domain.csproj src/PingWatch.Domain/
COPY src/PingWatch.Application/PingWatch.Application.csproj src/PingWatch.Application/
COPY src/PingWatch.Infrastructure/PingWatch.Infrastructure.csproj src/PingWatch.Infrastructure/
COPY src/PingWatch.Worker/PingWatch.Worker.csproj src/PingWatch.Worker/
RUN dotnet restore src/PingWatch.Worker/PingWatch.Worker.csproj
COPY src/ src/
RUN dotnet publish src/PingWatch.Worker/PingWatch.Worker.csproj -c Release --no-restore -o /app

# The ASP.NET image, because the worker serves its own health endpoints.
FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app .
# A new volume mounted here takes this owner, so the app can write to it without being root.
RUN mkdir -p /keys /logs && chown "$APP_UID" /keys /logs
USER $APP_UID
EXPOSE 8080
# Ready means the scheduler has completed a cycle in the last minute.
HEALTHCHECK --interval=10s --timeout=5s --start-period=90s --retries=6 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/ready HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\n\\r\\n' >&3 && head -n 1 <&3 | grep -q ' 200 '"]
ENTRYPOINT ["dotnet", "PingWatch.Worker.dll"]