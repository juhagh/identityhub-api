FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src

COPY src/IdentityHub.Domain/IdentityHub.Domain.csproj src/IdentityHub.Domain/
COPY src/IdentityHub.Application/IdentityHub.Application.csproj src/IdentityHub.Application/
COPY src/IdentityHub.Infrastructure/IdentityHub.Infrastructure.csproj src/IdentityHub.Infrastructure/
COPY src/IdentityHub.API/IdentityHub.API.csproj src/IdentityHub.API/
COPY Directory.Build.props Directory.Packages.props ./

RUN dotnet restore src/IdentityHub.API/IdentityHub.API.csproj

COPY . .

RUN dotnet publish src/IdentityHub.API/IdentityHub.API.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4 AS final
WORKDIR /app

COPY --from=build /app/publish .

EXPOSE 8080
ENTRYPOINT ["dotnet", "IdentityHub.API.dll"]
