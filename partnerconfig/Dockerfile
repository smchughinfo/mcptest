FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY PartnerConfig.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
RUN mkdir /data && chown $APP_UID /data
COPY --from=build /out .
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080 PartnerConfig__DbPath=/data/partnerconfig.db
EXPOSE 8080
ENTRYPOINT ["dotnet", "PartnerConfig.dll"]
