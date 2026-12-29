# Builder (console app) image. Run it from the repository root, against the service on the compose network:
#   docker compose run --rm -it builder

# ---- Build: the .NET SDK image ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json ./
COPY src/Pizza.Pricing/Pizza.Pricing.csproj src/Pizza.Pricing/
COPY src/Pizza.Builder/Pizza.Builder.csproj src/Pizza.Builder/
RUN dotnet restore src/Pizza.Builder/Pizza.Builder.csproj

COPY src/Pizza.Pricing/ src/Pizza.Pricing/
COPY src/Pizza.Builder/ src/Pizza.Builder/
RUN dotnet publish src/Pizza.Builder/Pizza.Builder.csproj -c Release -o /app --no-restore

# ---- Run: the .NET runtime image (no ASP.NET needed) ----
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "Pizza.Builder.dll"]
