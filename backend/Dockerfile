FROM mcr.microsoft.com/dotnet/sdk:8.0-alpine AS build
WORKDIR /src

COPY VitrineFlow.Api.csproj ./
RUN dotnet restore

COPY . ./
RUN dotnet publish -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine-extra AS runtime
WORKDIR /app

RUN addgroup -S vitrineflow \
    && adduser -S vitrineflow -G vitrineflow

ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

COPY --from=build /app/publish ./
USER vitrineflow
ENTRYPOINT ["dotnet", "VitrineFlow.Api.dll"]
