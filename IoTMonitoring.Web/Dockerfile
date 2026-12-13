FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY IoTMonitoring.Shared/IoTMonitoring.Shared.csproj IoTMonitoring.Shared/
COPY IoTMonitoring.Web/IoTMonitoring.Web.csproj IoTMonitoring.Web/
RUN dotnet restore IoTMonitoring.Web/IoTMonitoring.Web.csproj

COPY IoTMonitoring.Shared/ IoTMonitoring.Shared/
COPY IoTMonitoring.Web/ IoTMonitoring.Web/
RUN dotnet publish IoTMonitoring.Web/IoTMonitoring.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "IoTMonitoring.Web.dll"]
