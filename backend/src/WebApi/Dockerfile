# Bygger och publicerar Web API med .NET 10
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

WORKDIR /src

COPY backend/src/Domain/Domain.csproj backend/src/Domain/
COPY backend/src/Application/Application.csproj backend/src/Application/
COPY backend/src/Infrastructure/Infrastructure.csproj backend/src/Infrastructure/
COPY backend/src/WebApi/WebApi.csproj backend/src/WebApi/

RUN dotnet restore backend/src/WebApi/WebApi.csproj

COPY backend/src/Domain/ backend/src/Domain/
COPY backend/src/Application/ backend/src/Application/
COPY backend/src/Infrastructure/ backend/src/Infrastructure/
COPY backend/src/WebApi/ backend/src/WebApi/

RUN dotnet publish backend/src/WebApi/WebApi.csproj \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

# Använder en mindre runtime-image utan utvecklingsverktyg
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_HTTP_PORTS=8080

EXPOSE 8080

COPY --from=build /app/publish .

USER $APP_UID

ENTRYPOINT ["dotnet", "WebApi.dll"]