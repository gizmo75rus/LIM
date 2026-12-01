# LIM
Laboratory infrastructure management

version 0.0.0.1

Initial data.

## Build and run

All projects target .NET 8. Install the .NET 8 SDK or a newer stable SDK allowed by
`global.json` (`rollForward: latestMajor`). Running the application and tests requires
the .NET 8 / ASP.NET Core 8 runtime. The SDK is already included in the Docker build image.

```powershell
dotnet restore LimsMain.sln
dotnet build LimsMain.sln --no-restore
dotnet test tests/LIM.UnitTests/LIM.UnitTests.csproj --no-restore
dotnet publish src/LIM.WebApi/LIM.WebApi.csproj -c Release
```

EF Core, the PostgreSQL provider and the Microsoft framework packages use version 8.
The tests validate the real PostgreSQL model and SQL generation without opening a
database connection; database integration still needs a separate PostgreSQL environment.

Build the WebApi container from the repository root:

```powershell
docker build -f src/LIM.WebApi/Dockerfile -t lim-webapi .
docker run --rm -p 8080:80 lim-webapi
```

The container explicitly listens on HTTP port 80. ASP.NET Core 8 images otherwise
[default to port 8080](https://learn.microsoft.com/en-us/dotnet/core/compatibility/containers/8.0/aspnet-port).
Configure application settings and PostgreSQL access for the deployment environment.
