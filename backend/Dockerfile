FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

COPY VitrineFlow.Api.csproj ./
COPY packages.lock.json ./
RUN dotnet restore --locked-mode

COPY . ./
RUN dotnet publish -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine-extra AS runtime
WORKDIR /app

RUN addgroup -S vitrineflow \
    && adduser -S vitrineflow -G vitrineflow \
    && mkdir -p /var/lib/vitrineflow/data-protection \
    && chown -R vitrineflow:vitrineflow /var/lib/vitrineflow

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
ENV ASPNETCORE_HTTP_PORTS=8080
ENV AdminAuth__DataProtectionKeysPath=/var/lib/vitrineflow/data-protection
EXPOSE 8080

COPY --from=build /app/publish ./
USER vitrineflow
ENTRYPOINT ["dotnet", "VitrineFlow.Api.dll"]
