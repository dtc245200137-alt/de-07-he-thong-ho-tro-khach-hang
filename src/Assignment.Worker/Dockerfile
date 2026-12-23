FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props .
COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/Support.Infrastructure/Support.Infrastructure.csproj src/Support.Infrastructure/
COPY src/Assignment.Worker/Assignment.Worker.csproj src/Assignment.Worker/
RUN dotnet restore src/Assignment.Worker/Assignment.Worker.csproj

COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/Support.Infrastructure/ src/Support.Infrastructure/
COPY src/Assignment.Worker/ src/Assignment.Worker/
RUN dotnet publish src/Assignment.Worker/Assignment.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Assignment.Worker.dll"]
