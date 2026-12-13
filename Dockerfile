FROM node:22-bookworm-slim AS frontend
WORKDIR /build
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/index.html frontend/tsconfig.json frontend/vite.config.ts ./
COPY frontend/src/ ./src/
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
COPY server/WechatViewer.csproj server/
RUN dotnet restore server/WechatViewer.csproj
COPY server/ server/
RUN dotnet publish server/WechatViewer.csproj -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app/server
COPY --from=backend /publish/ ./
COPY --from=frontend /build/dist/ /app/frontend/dist/
ENV URLS=http://0.0.0.0:5080 \
    Archive__Path=/data \
    WebLogin__Required=true
EXPOSE 5080
USER $APP_UID
ENTRYPOINT ["dotnet", "WechatViewer.dll"]
