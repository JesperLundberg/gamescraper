# Build context is the repository root (see compose.yaml).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG TARGETARCH
WORKDIR /repo
COPY src/Gamescraper/Gamescraper.csproj src/Gamescraper/
RUN ARCH=$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH") && \
    dotnet restore src/Gamescraper/Gamescraper.csproj -r linux-$ARCH
COPY src/Gamescraper/ src/Gamescraper/
RUN ARCH=$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH") && \
    dotnet publish src/Gamescraper/Gamescraper.csproj -c Release -r linux-$ARCH --no-restore --self-contained false -o /app

FROM mcr.microsoft.com/dotnet/runtime:11.0
WORKDIR /app
COPY --from=build /app .
ENV DB_PATH=/data/gamescraper.sqlite
VOLUME /data
ENTRYPOINT ["dotnet", "Gamescraper.dll"]
