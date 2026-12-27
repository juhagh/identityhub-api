FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src

COPY src/IdentityHub.Domain/IdentityHub.Domain.csproj src/IdentityHub.Domain/
COPY src/IdentityHub.Application/IdentityHub.Application.csproj src/IdentityHub.Application/
COPY src/IdentityHub.Infrastructure/IdentityHub.Infrastructure.csproj src/IdentityHub.Infrastructure/
COPY src/IdentityHub.API/IdentityHub.API.csproj src/IdentityHub.API/
COPY Directory.Build.props Directory.Packages.props ./

RUN dotnet restore src/IdentityHub.API/IdentityHub.API.csproj

COPY . .

RUN dotnet publish src/IdentityHub.API/IdentityHub.API.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS final
WORKDIR /app

COPY --from=build /app/publish .

EXPOSE 8080
ENTRYPOINT ["dotnet", "IdentityHub.API.dll"]
