# Build stage: full SDK, only used to compile.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore first, in its own layer, so it is cached while only code changes.
COPY src/BillTriage.Api/BillTriage.Api.csproj src/BillTriage.Api/
RUN dotnet restore src/BillTriage.Api/BillTriage.Api.csproj
COPY src/ src/
RUN dotnet publish src/BillTriage.Api/BillTriage.Api.csproj -c Release -o /app --no-restore

# Runtime stage: ASP.NET runtime only, much smaller than the SDK image.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The base image listens on 8080 and provides a non-root user.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "BillTriage.Api.dll"]
