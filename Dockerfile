FROM node:22-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
ARG APP_VERSION=local
ENV APP_VERSION=$APP_VERSION
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /repo
COPY Directory.Build.props ./
COPY src/CalmNews.Core/CalmNews.Core.csproj src/CalmNews.Core/
COPY src/CalmNews.Infrastructure/CalmNews.Infrastructure.csproj src/CalmNews.Infrastructure/
COPY src/CalmNews.Api/CalmNews.Api.csproj src/CalmNews.Api/
RUN dotnet restore src/CalmNews.Api
COPY src/ src/
COPY eval/sources.json eval/
RUN dotnet publish src/CalmNews.Api -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /out ./
COPY --from=web /web/dist ./wwwroot
ARG APP_VERSION=local
ENV AppVersion=$APP_VERSION
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "CalmNews.Api.dll"]
