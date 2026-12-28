# Order service image. Build from the repository root:
#   docker compose up --build
# or
#   docker build -f src/Pizza.OrderService/Dockerfile .

# ---- Build: the .NET SDK image ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, from the project files only, so source edits don't redo the restore layer.
COPY global.json ./
COPY src/Pizza.Pricing/Pizza.Pricing.csproj src/Pizza.Pricing/
COPY src/Pizza.OrderService/Pizza.OrderService.csproj src/Pizza.OrderService/
RUN dotnet restore src/Pizza.OrderService/Pizza.OrderService.csproj

COPY src/Pizza.Pricing/ src/Pizza.Pricing/
COPY src/Pizza.OrderService/ src/Pizza.OrderService/
RUN dotnet publish src/Pizza.OrderService/Pizza.OrderService.csproj -c Release -o /app --no-restore

# ---- Run: the smaller ASP.NET runtime image ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# The database lives in /data, which docker-compose mounts as a named volume.
# Created here and owned by the non-root app user, so the volume starts out writable.
RUN mkdir /data && chown $APP_UID /data
ENV Database__Path=/data/orders.db \
    ASPNETCORE_HTTP_PORTS=8080

COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Pizza.OrderService.dll"]
