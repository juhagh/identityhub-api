FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:2a660309f71c98a08ed4f643fa97af262918c1ceb692121c05b08ad9b5e36e01 AS build
WORKDIR /src

COPY src/IdentityHub.Domain/IdentityHub.Domain.csproj src/IdentityHub.Domain/
COPY src/IdentityHub.Application/IdentityHub.Application.csproj src/IdentityHub.Application/
COPY src/IdentityHub.Infrastructure/IdentityHub.Infrastructure.csproj src/IdentityHub.Infrastructure/
COPY src/IdentityHub.API/IdentityHub.API.csproj src/IdentityHub.API/
COPY Directory.Build.props Directory.Packages.props ./

RUN dotnet restore src/IdentityHub.API/IdentityHub.API.csproj

COPY . .

RUN dotnet publish src/IdentityHub.API/IdentityHub.API.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:a84a78a01d38f9fe54058562a507c0fc24f9193625a4d3df124755a985d14d72 AS final
WORKDIR /app

COPY --from=build /app/publish .

EXPOSE 8080
ENTRYPOINT ["dotnet", "IdentityHub.API.dll"]
