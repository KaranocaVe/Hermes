FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build

WORKDIR /src
COPY . .

RUN dotnet publish src/Hermes.DbWorker/Hermes.DbWorker.csproj -c Release -o /out/Hermes.DbWorker
RUN dotnet publish src/Hermes.Server/Hermes.Server.csproj -c Release -o /out/Hermes.Server

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime

WORKDIR /app
COPY --from=build /out/Hermes.DbWorker ./Hermes.DbWorker
COPY --from=build /out/Hermes.Server ./Hermes.Server
COPY docker/backend-entrypoint.sh ./backend-entrypoint.sh

RUN chmod +x ./backend-entrypoint.sh

EXPOSE 5289

ENV ASPNETCORE_URLS=http://0.0.0.0:5289
ENV ASPNETCORE_ENVIRONMENT=Development

ENTRYPOINT ["./backend-entrypoint.sh"]

