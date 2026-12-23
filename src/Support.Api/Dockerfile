FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props .
COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/Support.Infrastructure/Support.Infrastructure.csproj src/Support.Infrastructure/
COPY src/Support.Api/Support.Api.csproj src/Support.Api/
RUN dotnet restore src/Support.Api/Support.Api.csproj

COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/Support.Infrastructure/ src/Support.Infrastructure/
COPY src/Support.Api/ src/Support.Api/
RUN dotnet publish src/Support.Api/Support.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Support.Api.dll"]
