FROM mcr.microsoft.com/dotnet/sdk:8.0@sha256:306301580fcaa5b445180e759db59309979002d1000669cb4cf58a567d0014bc AS build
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

FROM mcr.microsoft.com/dotnet/runtime:10.0@sha256:acad02eb5c4fbf57d15296f9c08d56cd4036e915bdae5b4dd48a06523d452617 AS final
WORKDIR /app
COPY --from=build /app/publish ./
USER $APP_UID
ENTRYPOINT ["dotnet", "VitrineFlow.CnpjEtl.dll"]
