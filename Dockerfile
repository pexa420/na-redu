FROM node:24-slim AS ekrani
WORKDIR /a
COPY aplikacija/package*.json ./
RUN npm ci --ignore-scripts
COPY aplikacija/ ./
RUN node kopiraj-lib.mjs

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS gradnja
WORKDIR /s
COPY server/NaRedu.Server.csproj ./
RUN dotnet restore
COPY server/ ./
RUN dotnet publish -c Release -o /izlaz --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=gradnja /izlaz ./
COPY --from=ekrani /a/www ./www
ENV WWW=/app/www ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "NaRedu.Server.dll"]
