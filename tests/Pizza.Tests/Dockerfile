# Test image: builds the whole solution in the SDK image; running the container runs the tests.
#   docker compose run --rm tests
#   docker compose run --rm tests --filter "FullyQualifiedName~Kitchen"   (extra args go to dotnet test)
# The service tests host the API in-process with their own temp SQLite file; they don't use the order-service container.
FROM mcr.microsoft.com/dotnet/sdk:10.0
WORKDIR /src

# Restore first, from the project files only, so source edits don't redo the restore layer.
COPY global.json ./
COPY src/Pizza.Pricing/Pizza.Pricing.csproj src/Pizza.Pricing/
COPY src/Pizza.OrderService/Pizza.OrderService.csproj src/Pizza.OrderService/
COPY src/Pizza.Builder/Pizza.Builder.csproj src/Pizza.Builder/
COPY tests/Pizza.Tests/Pizza.Tests.csproj tests/Pizza.Tests/
RUN dotnet restore tests/Pizza.Tests/Pizza.Tests.csproj

COPY src/ src/
COPY tests/ tests/
RUN dotnet build tests/Pizza.Tests/Pizza.Tests.csproj -c Release --no-restore

ENTRYPOINT ["dotnet", "test", "tests/Pizza.Tests/Pizza.Tests.csproj", "-c", "Release", "--no-build"]
