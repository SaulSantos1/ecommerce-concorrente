FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["src/Services/PaymentGateway/PaymentGateway.API/PaymentGateway.API.csproj", "src/Services/PaymentGateway/PaymentGateway.API/"]
RUN dotnet restore "src/Services/PaymentGateway/PaymentGateway.API/PaymentGateway.API.csproj"

COPY src/Services/PaymentGateway/PaymentGateway.API/ src/Services/PaymentGateway/PaymentGateway.API/
WORKDIR "/src/src/Services/PaymentGateway/PaymentGateway.API"
RUN dotnet build "PaymentGateway.API.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "PaymentGateway.API.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "PaymentGateway.API.dll"]
