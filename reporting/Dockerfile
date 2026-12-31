FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Compastian.Reporting.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
USER app
COPY --from=build /app/publish .
EXPOSE 8701
ENV ASPNETCORE_URLS=http://+:8701
ENTRYPOINT ["dotnet", "Compastian.Reporting.dll"]
