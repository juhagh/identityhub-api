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

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:5cc5fe85eb117efd296c76547c44d24ff2aea1e90000a881f0a1c15748efda60 AS final
WORKDIR /app

COPY --from=build /app/publish .

EXPOSE 8080
ENTRYPOINT ["dotnet", "IdentityHub.API.dll"]
