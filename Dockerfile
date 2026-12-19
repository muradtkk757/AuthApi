FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY AuthApi.sln ./
COPY src/AuthApi/AuthApi.csproj src/AuthApi/
RUN dotnet restore src/AuthApi/AuthApi.csproj

COPY src/AuthApi/ src/AuthApi/
RUN dotnet publish src/AuthApi/AuthApi.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
USER app
ENTRYPOINT ["dotnet", "AuthApi.dll"]
