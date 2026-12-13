FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY IoTMonitoring.Shared/IoTMonitoring.Shared.csproj IoTMonitoring.Shared/
COPY IoTMonitoring.Worker/IoTMonitoring.Worker.csproj IoTMonitoring.Worker/
RUN dotnet restore IoTMonitoring.Worker/IoTMonitoring.Worker.csproj

COPY IoTMonitoring.Shared/ IoTMonitoring.Shared/
COPY IoTMonitoring.Worker/ IoTMonitoring.Worker/
RUN dotnet publish IoTMonitoring.Worker/IoTMonitoring.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "IoTMonitoring.Worker.dll"]
