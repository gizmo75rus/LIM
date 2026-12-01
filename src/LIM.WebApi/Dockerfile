FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=80
EXPOSE 80
EXPOSE 443

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["global.json", "."]
COPY ["src/LIM.WebApi/LIM.WebApi.csproj", "src/LIM.WebApi/"]
COPY ["src/LIM.ApplicationCore/LIM.ApplicationCore.csproj", "src/LIM.ApplicationCore/"]
COPY ["src/LIM.Infrastructure/LIM.Infrastructure.csproj", "src/LIM.Infrastructure/"]
COPY ["src/LIM.SharedKernel/LIM.SharedKernel.csproj", "src/LIM.SharedKernel/"]
RUN dotnet restore "src/LIM.WebApi/LIM.WebApi.csproj"
COPY . .
WORKDIR "/src/src/LIM.WebApi"
RUN dotnet build "LIM.WebApi.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "LIM.WebApi.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "LIM.WebApi.dll"]
