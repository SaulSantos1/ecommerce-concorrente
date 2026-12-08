FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["src/Services/Store/Store.API/Store.API.csproj", "src/Services/Store/Store.API/"]
COPY ["src/Services/Store/Store.Infrastructure/Store.Infrastructure.csproj", "src/Services/Store/Store.Infrastructure/"]
COPY ["src/Services/Store/Store.Domain/Store.Domain.csproj", "src/Services/Store/Store.Domain/"]
RUN dotnet restore "src/Services/Store/Store.API/Store.API.csproj"

COPY src/Services/Store/ src/Services/Store/
WORKDIR "/src/src/Services/Store/Store.API"
RUN dotnet build "Store.API.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "Store.API.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Store.API.dll"]
