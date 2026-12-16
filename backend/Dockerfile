# Stage 1: restore and publish with the full SDK
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Copy the project file on its own first so the restore layer is cached
# until the package list changes.
COPY src/Ticketline.Api/Ticketline.Api.csproj src/Ticketline.Api/
RUN dotnet restore src/Ticketline.Api/Ticketline.Api.csproj

COPY src/ src/
RUN dotnet publish src/Ticketline.Api/Ticketline.Api.csproj -c Release -o /app --no-restore

# Stage 2: small runtime-only image, running as a non-root user
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Ticketline.Api.dll"]
