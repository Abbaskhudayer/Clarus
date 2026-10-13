# Bygger och publicerar Workern med .NET 10
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

COPY backend/src/Domain/Domain.csproj backend/src/Domain/
COPY backend/src/Application/Application.csproj backend/src/Application/
COPY backend/src/Infrastructure/Infrastructure.csproj backend/src/Infrastructure/
COPY backend/src/Worker/Worker.csproj backend/src/Worker/

RUN dotnet restore backend/src/Worker/Worker.csproj

COPY backend/src/Domain/ backend/src/Domain/
COPY backend/src/Application/ backend/src/Application/
COPY backend/src/Infrastructure/ backend/src/Infrastructure/
COPY backend/src/Worker/ backend/src/Worker/

RUN dotnet publish backend/src/Worker/Worker.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

# Använder en mindre runtime-image utan utvecklingsverktyg
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final

WORKDIR /app

ENV DOTNET_ENVIRONMENT=Production

COPY --from=build /app/publish .

USER $APP_UID

ENTRYPOINT ["dotnet", "Worker.dll"]
