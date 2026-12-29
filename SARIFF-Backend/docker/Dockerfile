FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["src/SARIFF.Core/SARIFF.Core.csproj", "src/SARIFF.Core/"]
COPY ["src/SARIFF.Infrastructure/SARIFF.Infrastructure.csproj", "src/SARIFF.Infrastructure/"]
COPY ["src/SARIFF.API/SARIFF.API.csproj", "src/SARIFF.API/"]
RUN dotnet restore "src/SARIFF.API/SARIFF.API.csproj"

COPY . .
RUN dotnet publish "src/SARIFF.API/SARIFF.API.csproj" -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
# Run as the image's built-in non-root user, not root. The log folder (Development's
# file log) must stay writable for it.
RUN mkdir -p /app/logs && chown app /app/logs
USER app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
# Memory (stress test 22 Dec 2026 F9): by default the API took 1.6 to 2.4 GB. Capped at a
# 384 MB heap with the workstation collector it ran at 333 MB, 125 calls a second, 0 errors.
# Room for three apps and Postgres on one 4 to 8 GB server. Override either in the host's env.
ENV DOTNET_GCHeapHardLimit=0x18000000 \
    DOTNET_gcServer=0
ENTRYPOINT ["dotnet", "SARIFF.API.dll"]
