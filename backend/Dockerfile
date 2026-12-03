# Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ExecutiveDesk.Api.csproj ./
RUN dotnet restore ExecutiveDesk.Api.csproj
COPY . .
RUN dotnet publish ExecutiveDesk.Api.csproj -c Release -o /app/publish --no-restore

# Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_ENVIRONMENT=Production
# Render truyền cổng qua biến PORT (mặc định 10000); chạy local mặc định 8080
ENTRYPOINT ["sh", "-c", "exec dotnet ExecutiveDesk.Api.dll --urls http://0.0.0.0:${PORT:-8080}"]
