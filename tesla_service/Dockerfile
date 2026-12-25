# Upstream v0.4.1 plus the missing two-stage steering wheel command.
FROM golang:1.25 AS signer
WORKDIR /src
RUN git clone --quiet --depth 1 --branch v0.4.1 https://github.com/teslamotors/vehicle-command.git . && \
    test "$(git rev-parse HEAD)" = "49977a18fd68567501d59e16a6c9e4a8b9348544" && go mod download
COPY signer/wheel*.go ./pkg/vehicle/
COPY signer/wheel.patch /tmp/wheel.patch
ENV CGO_ENABLED=0
RUN sed -i 's/\r$//' /tmp/wheel.patch && git apply /tmp/wheel.patch && \
    go test ./pkg/vehicle -run '^TestWheelAction$' && \
    go build -trimpath -o /usr/local/bin/tesla-http-proxy ./cmd/tesla-http-proxy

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
