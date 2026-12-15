# Builds and runs HomeStudio.Api. Railway picks this file up automatically.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first so package downloads are cached between builds.
COPY global.json nuget.config ./
COPY HomeStudio.Api/HomeStudio.Api.csproj HomeStudio.Api/
COPY HomeStudio.Shared/HomeStudio.Shared.csproj HomeStudio.Shared/
RUN dotnet restore HomeStudio.Api/HomeStudio.Api.csproj

COPY HomeStudio.Api/ HomeStudio.Api/
COPY HomeStudio.Shared/ HomeStudio.Shared/
RUN dotnet publish HomeStudio.Api/HomeStudio.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# Railway sets PORT; Program.cs listens on it. 8080 is the fallback.
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "HomeStudio.Api.dll"]
