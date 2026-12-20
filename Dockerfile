# AI Arena spectator server (API, SignalR channel, match generation) with the React app.
#   docker build -t ai-arena .
#   docker run -p 8080:8080 -e Database__Provider=postgres -e ConnectionStrings__Arena="Host=...;Database=arena;Username=...;Password=..." ai-arena

FROM node:20-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npx tsc --noEmit && npx vite build --outDir /out/wwwroot --emptyOutDir

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/AiArena.Server -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
COPY --from=web /out/wwwroot ./wwwroot
ENV Urls=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "AiArena.Server.dll"]
