FROM tesla/vehicle-command:0.4.1 AS signer
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY TeslaService.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /publish/ .
COPY --from=signer /usr/local/bin/tesla-http-proxy /usr/local/bin/tesla-http-proxy
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8099 8100
ENTRYPOINT ["/bin/sh", "-c", "umask 077; exec dotnet TeslaService.dll"]
