FROM mcr.microsoft.com/dotnet/sdk:8.0@sha256:bb32ba3ba3ea36e38572d9d8db76fa15f7cbf722f3f886e06bca6d528bd4fba8 AS build
WORKDIR /src
COPY VitrineFlow.CnpjEtl.csproj ./
COPY packages.lock.json ./
RUN dotnet restore VitrineFlow.CnpjEtl.csproj --locked-mode
COPY . ./
RUN dotnet publish VitrineFlow.CnpjEtl.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:8.0@sha256:a27922704a14d6d1ce103697aa3efa885902db33651b41a84ad1594fdf5be66e AS final
WORKDIR /app
COPY --from=build /app/publish ./
USER $APP_UID
ENTRYPOINT ["dotnet", "VitrineFlow.CnpjEtl.dll"]
