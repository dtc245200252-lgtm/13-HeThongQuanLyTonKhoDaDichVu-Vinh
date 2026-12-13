# Stage 1: Build & Publish (.NET 10 SDK)
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
RUN apk add --no-cache gcompat libstdc++
WORKDIR /src

COPY proto/ proto/
COPY order-service/Order.Api/Order.Api.csproj order-service/Order.Api/
RUN dotnet restore order-service/Order.Api/Order.Api.csproj

COPY order-service/Order.Api/ order-service/Order.Api/
RUN dotnet publish order-service/Order.Api/Order.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

# Stage 2: Runtime (ASP.NET Core 10 Alpine - co san wget cho HEALTHCHECK)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS final
RUN apk add --no-cache icu-libs
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
WORKDIR /app

COPY --from=build /app/publish .

EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --start-period=10s --retries=5 \
  CMD wget -qO- http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "Order.Api.dll"]

