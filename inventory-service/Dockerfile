# Stage 1: Build & Publish (.NET 10 SDK)
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
RUN apk add --no-cache gcompat libstdc++
WORKDIR /src

COPY proto/ proto/
COPY inventory-service/Inventory.Api/Inventory.Api.csproj inventory-service/Inventory.Api/
RUN dotnet restore inventory-service/Inventory.Api/Inventory.Api.csproj

COPY inventory-service/Inventory.Api/ inventory-service/Inventory.Api/
RUN dotnet publish inventory-service/Inventory.Api/Inventory.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

# Stage 2: Runtime (ASP.NET Core 10 Alpine - co san wget cho HEALTHCHECK)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS final
RUN apk add --no-cache icu-libs
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
WORKDIR /app

COPY --from=build /app/publish .

EXPOSE 8081 9090
HEALTHCHECK --interval=10s --timeout=3s --start-period=10s --retries=5 \
  CMD wget -qO- http://127.0.0.1:8081/health || exit 1

ENTRYPOINT ["dotnet", "Inventory.Api.dll"]
