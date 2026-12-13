FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY IoTMonitoring.Simulator/IoTMonitoring.Simulator.csproj IoTMonitoring.Simulator/
RUN dotnet restore IoTMonitoring.Simulator/IoTMonitoring.Simulator.csproj

COPY IoTMonitoring.Simulator/ IoTMonitoring.Simulator/
RUN dotnet publish IoTMonitoring.Simulator/IoTMonitoring.Simulator.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "IoTMonitoring.Simulator.dll"]
