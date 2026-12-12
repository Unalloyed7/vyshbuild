FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props common.cs ./
COPY gateway/gateway.csproj gateway/
RUN dotnet restore gateway/gateway.csproj
COPY gateway/ gateway/
RUN dotnet publish gateway/gateway.csproj --no-restore -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "gateway.dll"]
