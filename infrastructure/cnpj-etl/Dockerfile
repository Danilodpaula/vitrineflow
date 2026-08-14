FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:e1fc6e423f543119c406d24e2e687d67c569f18f04a37a8b0005d80ad0dcee80 AS build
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
