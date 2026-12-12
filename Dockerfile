# syntax=docker/dockerfile:1

# Build stage: restore from project files first so package downloads are cached
# unless a project file changes.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ResolveDesk.slnx global.json ./
COPY src/ResolveDesk.Domain/ResolveDesk.Domain.csproj src/ResolveDesk.Domain/
COPY src/ResolveDesk.Application/ResolveDesk.Application.csproj src/ResolveDesk.Application/
COPY src/ResolveDesk.Infrastructure/ResolveDesk.Infrastructure.csproj src/ResolveDesk.Infrastructure/
COPY src/ResolveDesk.Web/ResolveDesk.Web.csproj src/ResolveDesk.Web/
RUN dotnet restore src/ResolveDesk.Web/ResolveDesk.Web.csproj

COPY src/ src/
RUN dotnet publish src/ResolveDesk.Web/ResolveDesk.Web.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

# Runtime stage: only the published application, running as the built-in
# non-root "app" user from the ASP.NET Core image.
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app

COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0

USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "ResolveDesk.Web.dll"]
